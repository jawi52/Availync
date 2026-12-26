using System.Net;
using Availync.Api.Auth;
using Availync.Api.Contracts;
using Availync.Api.Services;
using Availync.Data.Catalogue;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/provider/portfolio")]
[Authorize(Policy = AuthPolicies.ProviderOnboarding)]
public sealed class ProviderPortfolioController(
    ICurrentUser currentUser,
    IProviderPortfolioRepository repository,
    IProviderIndexRefresher indexRefresher,
    IConfiguration? configuration = null)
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
        var validation = ValidateRequest(request, configuration);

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

        var validation = ValidateRequest(request, configuration);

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
        ProviderPortfolioRequest request,
        IConfiguration? configuration = null)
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

        if (!Uri.TryCreate(request.MediaUrl.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            return "Media URL must be a valid HTTPS URL without embedded credentials.";
        }

        if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
        {
            return "Media URL host is not allowed.";
        }

        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IsDisallowedIp(ip))
            return "Media URL cannot target private, loopback, or link-local IP addresses.";

        var allowedHosts = configuration?.GetSection("Portfolio:AllowedMediaHosts").Get<string[]>();
        if (allowedHosts is { Length: > 0 })
        {
            bool allowed = allowedHosts.Any(h =>
                !string.IsNullOrWhiteSpace(h) &&
                (uri.Host.Equals(h.Trim(), StringComparison.OrdinalIgnoreCase) ||
                 uri.Host.EndsWith("." + h.Trim().TrimStart('.'), StringComparison.OrdinalIgnoreCase)));
            if (!allowed)
                return "Media URL host is not in the allowed media host list.";
        }

        return null;
    }

    private static bool IsDisallowedIp(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) ||
            ip.Equals(IPAddress.None) || ip.Equals(IPAddress.IPv6None))
            return true;

        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();

        var bytes = ip.GetAddressBytes();
        if (bytes.Length == 4)
        {
            if (bytes[0] == 10 || bytes[0] == 127 || bytes[0] == 0) return true;
            if (bytes[0] == 169 && bytes[1] == 254) return true;
            if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return true;
            if (bytes[0] == 192 && bytes[1] == 168) return true;
            if (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127) return true;
            return false;
        }

        if (bytes.Length == 16)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast) return true;
            if ((bytes[0] & 0xFE) == 0xFC) return true;
        }

        return false;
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

// Manages provider portfolio items with onboarding authorization and strict HTTPS media URL validation.
