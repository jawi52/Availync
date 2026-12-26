using Availync.Api.Extensions;
using Availync.Core.Models;
using Availync.Engine.Search;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Availync.Api.Search;

[IgnoreAntiforgeryToken]
[ApiController]
[Route("api/search")]
[EnableRateLimiting(AuthExtensions.PublicSearchRateLimitPolicy)]
public sealed class SearchController : ControllerBase
{
    private readonly EngineHost _host;
    private readonly SearchPipeline _pipeline;

    public SearchController(
        EngineHost host,
        SearchPipeline pipeline)
    {
        _host = host;
        _pipeline = pipeline;
    }

    [HttpGet("autocomplete")]
    public IActionResult Autocomplete(
        [FromQuery] string? q,
        [FromQuery] string? type,
        [FromQuery] int? categoryId,
        [FromQuery] int limit = 8)
    {
        if (string.IsNullOrWhiteSpace(type) ||
            (!type.Equals(
                "category",
                StringComparison.OrdinalIgnoreCase) &&
             !type.Equals(
                "skill",
                StringComparison.OrdinalIgnoreCase)))
        {
            return BadRequest(new
            {
                errors = new[]
                {
                    "type must be 'category' or 'skill'."
                }
            });
        }

        if (type.Equals(
            "skill",
            StringComparison.OrdinalIgnoreCase) &&
            categoryId is not > 0)
        {
            return BadRequest(new
            {
                errors = new[]
                {
                    "categoryId is required and must be positive " +
                    "for skill autocomplete."
                }
            });
        }

        if (limit < 1 || limit > 20)
        {
            return BadRequest(new
            {
                errors = new[]
                {
                    "limit must be between 1 and 20."
                }
            });
        }

        if (!_host.IsReady)
        {
            return StatusCode(503, new
            {
                error = "Search engine is initializing."
            });
        }

        return Ok(new
        {
            query = q ?? string.Empty,
            type,
            categoryId,
            suggestions = _host.Autocomplete(
                type,
                q ?? string.Empty,
                categoryId,
                limit)
        });
    }

    [HttpPost]
    public IActionResult Search(
        [FromBody] SearchQuery? query)
    {
        if (query is null)
        {
            return BadRequest(new
            {
                errors = new[]
                {
                    "A search query body is required."
                }
            });
        }

        if (!_host.IsReady)
        {
            return StatusCode(503, new
            {
                error = "Search engine is initializing."
            });
        }

        var snapshot = _host.CurrentSnapshot;

        var outcome = _pipeline.Search(
            snapshot,
            query);

        if (!outcome.IsValid)
        {
            return BadRequest(new
            {
                errors = outcome.ValidationErrors
            });
        }

        return Ok(ToApiResponse(
            snapshot,
            outcome));
    }

    [HttpPost("relaxed")]
    public IActionResult RelaxedSearch(
        [FromBody] RelaxedSearchRequest? request)
    {
        if (request?.Query is null)
        {
            return BadRequest(new
            {
                errors = new[]
                {
                    "query is required."
                }
            });
        }

        if (request.AcceptedRelaxations is null)
        {
            return BadRequest(new
            {
                errors = new[]
                {
                    "acceptedRelaxations is required."
                }
            });
        }

        if (!_host.IsReady)
        {
            return StatusCode(503, new
            {
                error = "Search engine is initializing."
            });
        }

        var snapshot = _host.CurrentSnapshot;

        var outcome = _pipeline.SearchRelaxed(
            snapshot,
            request.Query,
            request.AcceptedRelaxations);

        if (!outcome.IsValid)
        {
            return BadRequest(new
            {
                errors = outcome.ValidationErrors
            });
        }

        return Ok(ToApiResponse(
            snapshot,
            outcome));
    }

    private static object ToApiResponse(
        SearchSnapshot snapshot,
        SearchOutcome outcome)
    {
        return new
        {
            results = outcome.Hits.Select(hit =>
            {
                snapshot.Providers.TryGetValue(
                    hit.Match.ProviderId,
                    out var provider);

                return new
                {
                    provider = provider is null
                        ? null
                        : new
                        {
                            id = provider.Id,
                            name = provider.Name,
                            rating = provider.RatingAvg,
                            reviewCount = provider.ReviewCount,
                            completedJobs = provider.CompletedJobs,
                            claimedExperienceYears =
                                provider.ClaimedExperienceYears
                        },

                    score = hit.Match.RankingScore,
                    distanceKm = hit.Match.DistanceKm,
                    budgetStatus =
                        hit.Match.BudgetStatus.ToString(),
                    quotedPrice = hit.Match.QuotedPrice,
                    reasons = hit.Match.ScoreExplanations,
                    relaxedRequirements = hit.RelaxedRequirements,
                    isRelaxed = hit.IsRelaxed,
                    isNearMissAvailability = hit.IsNearMissAvailability,
                    availabilityOffsetMinutes = hit.AvailabilityOffsetMinutes,
                    availabilityNote = hit.AvailabilityNote
                };
            }),

            stageFunnel = outcome.Funnel,
            independentCounts = outcome.IndependentCounts,
            diagnosis = outcome.Diagnosis,
            relaxationSuggestions = outcome.Suggestions,
            appliedRelaxations = outcome.AppliedOverrides
        };
    }
}

public sealed record RelaxedSearchRequest(
    SearchQuery? Query,
    SearchOverrides? AcceptedRelaxations);

// Exposes rate-limited autocomplete, structured provider search, and relaxed search endpoints.
