using Availync.Api.Extensions;
using Availync.Api.Search;
using Availync.Core.Models;
using Availync.Engine.Search;
using Availync.Engine.TeamBuilder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/team-builder")]
[AllowAnonymous]
[EnableRateLimiting(AuthExtensions.PublicSearchRateLimitPolicy)]
public sealed class TeamBuilderController(
    EngineHost engineHost,
    SearchPipeline searchPipeline,
    GreedyWeightedSetCover teamBuilder) : ControllerBase
{
    private const int MaxRequiredCategories = 10;

    [HttpPost]
    public IActionResult BuildTeam(TeamBuilderRequest request)
    {
        if (request.RequiredCategoryIds is null ||
            request.RequiredCategoryIds.Count == 0 ||
            request.RequiredCategoryIds.Any(id => id <= 0))
        {
            return BadRequest(new
            {
                message = "Select at least one valid service category."
            });
        }

        var distinctCategoryIds = request.RequiredCategoryIds.Distinct().ToArray();
        if (distinctCategoryIds.Length > MaxRequiredCategories)
        {
            return BadRequest(new
            {
                message = $"Select at most {MaxRequiredCategories} service categories per team-builder request."
            });
        }

        if (request.CustomerLatitude is null ||
            request.CustomerLongitude is null ||
            request.SearchRadiusKm is null)
        {
            return BadRequest(new
            {
                message = "Customer latitude, longitude and search radius are required."
            });
        }

        if (!engineHost.IsReady)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "The provider search engine is not ready." });

        var snapshot = engineHost.CurrentSnapshot;
        var candidatesByProvider =
            new Dictionary<int, Dictionary<int, TeamListing>>();

        foreach (int categoryId in distinctCategoryIds)
        {
            var query = new SearchQuery
            {
                CategoryId = categoryId,
                RequiredSkillIds = new HashSet<int>(),
                CustomerLatitude = request.CustomerLatitude.Value,
                CustomerLongitude = request.CustomerLongitude.Value,
                SearchRadiusKm = request.SearchRadiusKm.Value,
                RequestedStartUtc = request.RequestedStartUtc,
                RequestedEndUtc = request.RequestedEndUtc,
                Budget = request.Budget,
                TopK = 100
            };

            var search = searchPipeline.Search(snapshot, query);
            if (!search.IsValid)
            {
                return BadRequest(new
                {
                    message = "The team-builder search preferences are invalid.",
                    errors = search.ValidationErrors
                });
            }

            foreach (var hit in search.Hits)
            {
                if (!snapshot.Providers.TryGetValue(
                    hit.Match.ProviderId,
                    out var provider))
                {
                    continue;
                }

                var listing = provider.Services.Values.FirstOrDefault(
                    item => item.CategoryId == categoryId);

                if (listing is null)
                    continue;

                if (!candidatesByProvider.TryGetValue(
                    provider.Id,
                    out var providerListings))
                {
                    providerListings = new Dictionary<int, TeamListing>();
                    candidatesByProvider.Add(provider.Id, providerListings);
                }

                providerListings[categoryId] = new TeamListing(
                    categoryId,
                    listing.PriceModel,
                    listing.PriceAmount);
            }
        }

        var candidates = candidatesByProvider
            .OrderBy(pair => pair.Key)
            .Select(pair => new TeamProviderCandidate(
                pair.Key,
                pair.Value.Values.OrderBy(item => item.CategoryId).ToArray()))
            .ToArray();

        var result = teamBuilder.Build(new TeamBuilderInput(
            request.RequiredCategoryIds,
            candidates));

        return Ok(result);
    }
}

public sealed record TeamBuilderRequest
{
    public IReadOnlyList<int> RequiredCategoryIds { get; init; } =
        Array.Empty<int>();

    public double? CustomerLatitude { get; init; }
    public double? CustomerLongitude { get; init; }
    public double? SearchRadiusKm { get; init; }
    public DateTime? RequestedStartUtc { get; init; }
    public DateTime? RequestedEndUtc { get; init; }
    public decimal? Budget { get; init; }
}

// Runs rate-limited greedy set-cover team matching capped at ten distinct categories per request.
