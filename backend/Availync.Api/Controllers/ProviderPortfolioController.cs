using Availync.Api.Auth;
using Availync.Api.Contracts;
using Availync.Api.Services;
using Availync.Data.Catalogue;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/provider/portfolio")]
[Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
public sealed class ProviderPortfolioController(
    ICurrentUser currentUser,
    IProviderPortfolioRepository repository,
    IProviderIndexRefresher indexRefresher)
    : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetItems(
        CancellationToken cancellationToken)
    {
        var providerId = currentUser.RequireUserId();

        var items = await repository.GetItemsAsync(
            providerId,
            cancellationToken);

        return Ok(items);
    }


    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetItemById(int id, CancellationToken cancellationToken)
    {
        if (id <= 0) return BadRequest(new { error = "Portfolio item ID must be greater than zero." });
        var providerId = currentUser.RequireUserId();
        var item = (await repository.GetItemsAsync(providerId, cancellationToken))
            .FirstOrDefault(entry => entry.Id == id);
        return item is null ? NotFound(new { error = "Portfolio item not found." }) : Ok(item);
    }

    [HttpPost]
    public async Task<IActionResult> CreateItem(
        [FromBody] ProviderPortfolioRequest request,
        CancellationToken cancellationToken)
    {
        var validation = ValidateRequest(request);

        if (validation is not null)
            return BadRequest(new { error = validation });

        var providerId = currentUser.RequireUserId();

        var itemId = await repository.CreateItemAsync(
            providerId,
            ToWriteModel(request),
            cancellationToken);
        await indexRefresher.RefreshProviderAsync(providerId);

        return CreatedAtAction(
            nameof(GetItemById),
            new { id = itemId },
            new
            {
                itemId,
                verificationLabel = "Provider-submitted, not verified",
                message = "Portfolio item created successfully."
            });
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateItem(
        int id,
        [FromBody] ProviderPortfolioRequest request,
        CancellationToken cancellationToken)
    {
        if (id <= 0)
            return BadRequest(new { error = "Portfolio item ID must be greater than zero." });

        var validation = ValidateRequest(request);

        if (validation is not null)
            return BadRequest(new { error = validation });

        var providerId = currentUser.RequireUserId();

        var updated = await repository.UpdateItemAsync(
            providerId,
            id,
            ToWriteModel(request),
            cancellationToken);

        if (!updated)
            return NotFound(new { error = "Portfolio item not found." });

        await indexRefresher.RefreshProviderAsync(providerId);
        return Ok(new
        {
            message = "Portfolio item updated successfully.",
            verificationLabel = "Provider-submitted, not verified"
        });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteItem(
        int id,
        CancellationToken cancellationToken)
    {
        if (id <= 0)
            return BadRequest(new { error = "Portfolio item ID must be greater than zero." });

        var providerId = currentUser.RequireUserId();

        var deleted = await repository.DeleteItemAsync(
            providerId,
            id,
            cancellationToken);

        if (!deleted)
            return NotFound(new { error = "Portfolio item not found." });

        await indexRefresher.RefreshProviderAsync(providerId);
        return Ok(new
        {
            message = "Portfolio item deleted successfully."
        });
    }

    private static string? ValidateRequest(
        ProviderPortfolioRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            return "Title is required.";

        if (request.Title.Length > 150)
            return "Title cannot exceed 150 characters.";

        if (request.Description?.Length > 2000)
            return "Description cannot exceed 2000 characters.";

        if (string.IsNullOrWhiteSpace(request.MediaUrl))
            return "Media URL is required.";

        if (request.MediaUrl.Length > 500)
            return "Media URL cannot exceed 500 characters.";

        if (!Uri.TryCreate(
                request.MediaUrl,
                UriKind.Absolute,
                out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps
                && uri.Scheme != Uri.UriSchemeHttp))
        {
            return "Media URL must be a valid HTTP or HTTPS URL.";
        }

        return null;
    }

    private static ProviderPortfolioWriteModel ToWriteModel(
        ProviderPortfolioRequest request)
    {
        return new ProviderPortfolioWriteModel(
            request.Title.Trim(),
            request.Description?.Trim(),
            request.MediaUrl.Trim());
    }
}