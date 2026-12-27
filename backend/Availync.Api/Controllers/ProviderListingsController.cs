using Availync.Api.Auth;
using Availync.Api.Contracts;
using Availync.Api.Services;
using Availync.Data.Catalogue;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/provider/listings")]
[Authorize(Policy = AuthPolicies.ProviderOnboarding)]
public sealed class ProviderListingsController(
    ICurrentUser currentUser,
    IProviderListingRepository repository,
    IProviderIndexRefresher indexRefresher)
    : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetListings(
        CancellationToken cancellationToken)
    {
        var providerId = currentUser.RequireUserId();

        var listings = await repository.GetListingsAsync(
            providerId,
            cancellationToken);

        return Ok(listings);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetListingById(int id, CancellationToken cancellationToken)
    {
        if (id <= 0) return BadRequest(new { error = "Listing ID must be greater than zero." });
        var providerId = currentUser.RequireUserId();
        var listing = (await repository.GetListingsAsync(providerId, cancellationToken))
            .FirstOrDefault(item => item.Id == id);
        return listing is null ? NotFound(new { error = "Listing not found." }) : Ok(listing);
    }

    [HttpPost]
    public async Task<IActionResult> CreateListing(
        [FromBody] ProviderListingRequest request,
        CancellationToken cancellationToken)
    {
        var validation = ValidateRequest(request);

        if (validation is not null)
            return BadRequest(new { error = validation });

        var providerId = currentUser.RequireUserId();

        try
        {
            var model = ToWriteModel(request);

            var listingId = await repository.CreateListingAsync(
                providerId,
                model,
                cancellationToken);

            await indexRefresher.RefreshProviderAsync(providerId);

            return CreatedAtAction(
                nameof(GetListingById),
                new { id = listingId },
                new
                {
                    listingId,
                    message = "Listing created successfully."
                });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            return Conflict(new
            {
                error = "You already have a listing for this category."
            });
        }
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateListing(
        int id,
        [FromBody] ProviderListingRequest request,
        CancellationToken cancellationToken)
    {
        if (id <= 0)
            return BadRequest(new { error = "Listing ID must be greater than zero." });

        var validation = ValidateRequest(request);

        if (validation is not null)
            return BadRequest(new { error = validation });

        var providerId = currentUser.RequireUserId();

        try
        {
            var updated = await repository.UpdateListingAsync(
                providerId,
                id,
                ToWriteModel(request),
                cancellationToken);

            if (!updated)
                return NotFound(new { error = "Listing not found." });

            await indexRefresher.RefreshProviderAsync(providerId);

            return Ok(new
            {
                message = "Listing updated successfully."
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            return Conflict(new
            {
                error = "You already have a listing for this category."
            });
        }
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteListing(
        int id,
        CancellationToken cancellationToken)
    {
        if (id <= 0)
            return BadRequest(new { error = "Listing ID must be greater than zero." });

        var providerId = currentUser.RequireUserId();

        var deleted = await repository.DeleteListingAsync(
            providerId,
            id,
            cancellationToken);

        if (!deleted)
            return NotFound(new { error = "Listing not found." });

        await indexRefresher.RefreshProviderAsync(providerId);

        return Ok(new
        {
            message = "Listing deactivated successfully."
        });
    }

    private static string? ValidateRequest(ProviderListingRequest? request)
    {
        if (request is null)
            return "Listing payload is required.";

        if (request.CategoryId <= 0)
            return "Category ID must be greater than zero.";

        if (string.IsNullOrWhiteSpace(request.Title))
            return "Listing title is required.";

        if (request.Title.Trim().Length > 150)
            return "Listing title cannot exceed 150 characters.";

        if (request.Description?.Length > 2000)
            return "Description cannot exceed 2000 characters.";

        var effectivePriceModel = ResolvePriceModel(request);
        if (string.IsNullOrWhiteSpace(effectivePriceModel))
            return "Price model is required.";

        if (!new[] { "Fixed", "Starting", "Hourly", "Quote" }
            .Contains(effectivePriceModel, StringComparer.OrdinalIgnoreCase))
        {
            return "Price model must be Fixed, Starting, Hourly, or Quote.";
        }

        var effectivePriceAmount = ResolvePriceAmount(request);
        if (effectivePriceAmount < 0)
            return "Price cannot be negative.";

        if (!string.Equals(effectivePriceModel, "Quote", StringComparison.OrdinalIgnoreCase)
            && !effectivePriceAmount.HasValue)
        {
            return "A price is required for Fixed, Starting, and Hourly listings.";
        }

        if (request.SkillIds is null)
            return "Skill IDs cannot be null.";

        if (request.SkillIds.Any(id => id <= 0))
            return "Skill IDs must be greater than zero.";

        if (request.SkillIds.Distinct().Count() != request.SkillIds.Count)
            return "Duplicate skill IDs are not allowed.";

        return null;
    }

    private static string ResolvePriceModel(ProviderListingRequest request) =>
        (!string.IsNullOrWhiteSpace(request.PriceModel) ? request.PriceModel : request.PricingType ?? "").Trim();

    private static decimal? ResolvePriceAmount(ProviderListingRequest request) =>
        request.PriceAmount ?? request.BasePrice;

    private static ProviderListingWriteModel ToWriteModel(
        ProviderListingRequest request)
    {
        var priceModel = ResolvePriceModel(request);
        return new ProviderListingWriteModel(
            request.CategoryId,
            request.Title.Trim(),
            request.Description?.Trim(),
            (priceModel.ToUpperInvariant() switch { "FIXED" => "Fixed", "STARTING" => "Starting", "HOURLY" => "Hourly", "QUOTE" => "Quote", _ => priceModel }),
            ResolvePriceAmount(request),
            request.IsActive,
            request.SkillIds);
    }
}

// Exposes CRUD endpoints for provider service listings under onboarding authorization and search-index refreshes.
