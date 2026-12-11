using Availync.Api.Auth;
using Availync.Api.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Availync.Api.AI;

[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/ai/search")]
[AllowAnonymous]
[EnableRateLimiting(AuthExtensions.AiRateLimitPolicy)]
public sealed class NlpSearchController : ControllerBase
{
    private readonly INlpSearchService _nlpSearch;

    public NlpSearchController(INlpSearchService nlpSearch)
    {
        _nlpSearch = nlpSearch;
    }

    [HttpPost]
    public async Task<IActionResult> Search(
        [FromBody] NlpSearchRequest? request,
        CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Query))
            return BadRequest(new { error = "A natural-language query is required." });

        if (request.Query.Trim().Length > 500)
            return BadRequest(new { error = "Query must not exceed 500 characters." });

        var result = await _nlpSearch.ProcessAsync(request, ct);
        return Ok(result);
    }
}

[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/ai/assistant")]
[AllowAnonymous]
[EnableRateLimiting(AuthExtensions.AiRateLimitPolicy)]
public sealed class AssistantController : ControllerBase
{
    private readonly IAvailyncAssistantService _assistant;
    private readonly ICurrentUser _currentUser;

    public AssistantController(
        IAvailyncAssistantService assistant,
        ICurrentUser currentUser)
    {
        _assistant = assistant;
        _currentUser = currentUser;
    }

    [HttpPost("chat")]
    public async Task<IActionResult> Chat(
        [FromBody] AssistantChatRequest? request,
        CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Message))
            return BadRequest(new { error = "Message is required." });

        if (request.Message.Trim().Length > 1500)
            return BadRequest(new { error = "Message must not exceed 1500 characters." });

        var ownerKey = ResolveOwnerKey(request.GuestSessionId);
        try
        {
            var response = await _assistant.ChatAsync(request, ownerKey, ct);
            return Ok(response);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    [HttpGet("history/{conversationId}")]
    public IActionResult GetHistory(string conversationId, [FromQuery] string? guestSessionId)
    {
        if (string.IsNullOrWhiteSpace(conversationId) || conversationId.Length > 64)
            return BadRequest(new { error = "Invalid conversationId." });

        var ownerKey = ResolveOwnerKey(guestSessionId);
        try
        {
            var messages = _assistant.GetHistory(conversationId, ownerKey);
            return Ok(new AssistantHistoryResponse(conversationId, messages));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpDelete("{conversationId}")]
    public IActionResult Clear(string conversationId, [FromQuery] string? guestSessionId)
    {
        if (string.IsNullOrWhiteSpace(conversationId) || conversationId.Length > 64)
            return BadRequest(new { error = "Invalid conversationId." });

        var ownerKey = ResolveOwnerKey(guestSessionId);
        try
        {
            var cleared = _assistant.ClearConversation(conversationId, ownerKey);
            return Ok(new { conversationId, cleared });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    private string ResolveOwnerKey(string? guestSessionId)
    {
        if (_currentUser.UserId is int uid)
            return $"user:{uid}";

        var headerGuest = Request.Headers["X-Availync-Guest-Id"].FirstOrDefault();
        var candidate = !string.IsNullOrWhiteSpace(guestSessionId) ? guestSessionId.Trim() : headerGuest?.Trim();
        if (!string.IsNullOrWhiteSpace(candidate) && candidate.Length <= 64)
            return $"guest:{candidate}";

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return $"guest-ip:{ip}";
    }
}

[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/ai/health")]
[AllowAnonymous]
public sealed class AiHealthController : ControllerBase
{
    private readonly AiHealthService _healthService;

    public AiHealthController(AiHealthService healthService)
    {
        _healthService = healthService;
    }

    [HttpGet]
    public async Task<IActionResult> GetStatus(CancellationToken ct)
    {
        var report = await _healthService.GetStatusAsync(ct);
        return Ok(report);
    }
}
