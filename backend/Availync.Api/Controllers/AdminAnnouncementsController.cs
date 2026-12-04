using Availync.Api.Auth;
using Availync.Data.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Policy = AuthPolicies.Admin)]
public sealed class AdminAnnouncementsController : ControllerBase
{
    private readonly IAdminAnnouncementRepository _announcements;
    private readonly ICurrentUser _currentUser;

    public AdminAnnouncementsController(
        IAdminAnnouncementRepository announcements,
        ICurrentUser currentUser)
    {
        _announcements = announcements ?? throw new ArgumentNullException(nameof(announcements));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
    }

    [HttpGet("announcements")]
    public async Task<IActionResult> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => Ok(await _announcements.GetAllAsync(page, pageSize, ct));

    [HttpPost("announcements")]
    public async Task<IActionResult> CreateDraft(
        [FromBody] SaveAnnouncementApiRequest request,
        CancellationToken ct = default)
    {
        if (request == null) return BadRequest(new { error = "BadRequest", message = "Payload is required." });

        try
        {
            int id = await _announcements.CreateDraftAsync(_currentUser.RequireUserId(), new SaveAnnouncementCommand(
                request.Title,
                request.Message,
                request.Category ?? "General",
                request.Priority ?? "Normal",
                request.TargetAudience ?? "All",
                request.TargetProvince,
                request.TargetCity,
                request.TargetLocationId,
                request.ScheduledPublishUtc,
                request.ExpiresAtUtc), ct);

            return StatusCode(201, new { announcementId = id, status = "Draft" });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = "ValidationError", message = ex.Message });
        }
    }

    [HttpPut("announcements/{id:int}")]
    public async Task<IActionResult> UpdateDraft(
        int id,
        [FromBody] SaveAnnouncementApiRequest request,
        CancellationToken ct = default)
    {
        if (request == null) return BadRequest(new { error = "BadRequest", message = "Payload is required." });

        try
        {
            bool updated = await _announcements.UpdateDraftAsync(id, _currentUser.RequireUserId(), new SaveAnnouncementCommand(
                request.Title,
                request.Message,
                request.Category ?? "General",
                request.Priority ?? "Normal",
                request.TargetAudience ?? "All",
                request.TargetProvince,
                request.TargetCity,
                request.TargetLocationId,
                request.ScheduledPublishUtc,
                request.ExpiresAtUtc), ct);

            return updated
                ? Ok(new { announcementId = id, message = "Draft updated." })
                : NotFound(new { error = "NotFound", message = $"Draft announcement #{id} not found." });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = "ValidationError", message = ex.Message });
        }
    }

    [HttpPost("announcements/{id:int}/publish")]
    public async Task<IActionResult> Publish(int id, CancellationToken ct = default)
    {
        try
        {
            int deliveredCount = await _announcements.PublishAsync(id, _currentUser.RequireUserId(), ct);
            return Ok(new { announcementId = id, status = "Published", deliveredCount });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = "InvalidOperation", message = ex.Message });
        }
    }

    [HttpPost("announcements/{id:int}/deactivate")]
    public async Task<IActionResult> Deactivate(int id, CancellationToken ct = default)
    {
        bool ok = await _announcements.SetStatusAsync(id, _currentUser.RequireUserId(), "Deactivated", ct);
        return ok ? Ok(new { announcementId = id, status = "Deactivated" }) : NotFound();
    }

    [HttpPost("announcements/{id:int}/cancel")]
    public async Task<IActionResult> Cancel(int id, CancellationToken ct = default)
    {
        bool ok = await _announcements.SetStatusAsync(id, _currentUser.RequireUserId(), "Cancelled", ct);
        return ok ? Ok(new { announcementId = id, status = "Cancelled" }) : NotFound();
    }

    [HttpGet("audit-logs")]
    public async Task<IActionResult> GetAuditLogs(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 30,
        CancellationToken ct = default)
        => Ok(await _announcements.GetAuditLogsAsync(page, pageSize, ct));
}

public sealed record SaveAnnouncementApiRequest(
    string Title,
    string Message,
    string? Category,
    string? Priority,
    string? TargetAudience,
    string? TargetProvince,
    string? TargetCity,
    int? TargetLocationId,
    DateTime? ScheduledPublishUtc,
    DateTime? ExpiresAtUtc);
