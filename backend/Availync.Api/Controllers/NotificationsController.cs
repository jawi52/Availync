using Availync.Api.Auth;
using Availync.Data.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
public sealed class NotificationsController : ControllerBase
{
    private readonly INotificationRepository _notifications;
    private readonly ICurrentUser _currentUser;

    public NotificationsController(INotificationRepository notifications, ICurrentUser currentUser)
    {
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
    }

    [HttpGet]
    public async Task<IActionResult> GetNotifications(
        [FromQuery] bool? unreadOnly = null,
        [FromQuery] string? eventType = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? role = null,
        CancellationToken ct = default)
    {
        if (!TryNormalizeRole(role, out var normalizedRole))
        {
            return BadRequest(new { error = "ValidationError", message = "Invalid role filter. Allowed values are 'customer' or 'provider'." });
        }

        int userId = _currentUser.RequireUserId();
        var result = await _notifications.GetNotificationsAsync(userId, unreadOnly, eventType, page, pageSize, normalizedRole, ct);
        return Ok(result);
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> GetUnreadCount(
        [FromQuery] string? role = null,
        CancellationToken ct = default)
    {
        if (!TryNormalizeRole(role, out var normalizedRole))
        {
            return BadRequest(new { error = "ValidationError", message = "Invalid role filter. Allowed values are 'customer' or 'provider'." });
        }

        int userId = _currentUser.RequireUserId();
        int unreadCount = await _notifications.GetUnreadCountAsync(userId, normalizedRole, ct);
        return Ok(new { unreadCount });
    }

    [HttpPatch("{id:int}/read")]
    public async Task<IActionResult> MarkAsRead(int id, CancellationToken ct = default)
    {
        int userId = _currentUser.RequireUserId();
        bool updated = await _notifications.MarkAsReadAsync(id, userId, ct);
        if (!updated)
        {
            return NotFound(new { error = "NotFound", message = $"Notification #{id} was not found." });
        }

        return NoContent();
    }

    [HttpPatch("read-all")]
    public async Task<IActionResult> MarkAllAsRead(
        [FromQuery] string? role = null,
        CancellationToken ct = default)
    {
        if (!TryNormalizeRole(role, out var normalizedRole))
        {
            return BadRequest(new { error = "ValidationError", message = "Invalid role filter. Allowed values are 'customer' or 'provider'." });
        }

        int userId = _currentUser.RequireUserId();
        int updatedCount = await _notifications.MarkAllAsReadAsync(userId, normalizedRole, ct);
        return Ok(new { updatedCount });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct = default)
    {
        int userId = _currentUser.RequireUserId();
        bool deleted = await _notifications.DeleteAsync(id, userId, ct);
        if (!deleted)
        {
            return NotFound(new { error = "NotFound", message = $"Notification #{id} was not found." });
        }

        return NoContent();
    }

    [HttpDelete]
    public async Task<IActionResult> ClearAll(
        [FromQuery] string? role = null,
        CancellationToken ct = default)
    {
        if (!TryNormalizeRole(role, out var normalizedRole))
        {
            return BadRequest(new { error = "ValidationError", message = "Invalid role filter. Allowed values are 'customer' or 'provider'." });
        }

        int userId = _currentUser.RequireUserId();
        int deletedCount = await _notifications.DeleteAllAsync(userId, normalizedRole, ct);
        return Ok(new { deletedCount });
    }

    private static bool TryNormalizeRole(string? role, out string? normalized)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            normalized = null;
            return true;
        }

        var trimmed = role.Trim().ToLowerInvariant();
        if (trimmed is "customer" or "provider")
        {
            normalized = trimmed;
            return true;
        }

        normalized = null;
        return false;
    }

    [HttpGet("preferences")]
    public async Task<IActionResult> GetPreferences(CancellationToken ct = default)
    {
        int userId = _currentUser.RequireUserId();
        var prefs = await _notifications.GetPreferencesAsync(userId, ct);
        return Ok(prefs);
    }

    [HttpPut("preferences")]
    public async Task<IActionResult> UpdatePreferences(
        [FromBody] UpdatePreferencesApiRequest request,
        CancellationToken ct = default)
    {
        if (request == null)
        {
            return BadRequest(new { error = "BadRequest", message = "Preferences payload is required." });
        }

        int userId = _currentUser.RequireUserId();
        var updated = await _notifications.UpdatePreferencesAsync(
            userId,
            new UpdateNotificationPreferencesCommand(
                request.InAppEnabled,
                request.RequestUpdatesEnabled,
                request.OfferUpdatesEnabled,
                request.JobUpdatesEnabled,
                request.MessageAlertsEnabled,
                request.ReviewAlertsEnabled),
            ct);

        return Ok(updated);
    }
}

public sealed record UpdatePreferencesApiRequest(
    bool InAppEnabled,
    bool RequestUpdatesEnabled,
    bool OfferUpdatesEnabled,
    bool JobUpdatesEnabled,
    bool MessageAlertsEnabled,
    bool ReviewAlertsEnabled);
