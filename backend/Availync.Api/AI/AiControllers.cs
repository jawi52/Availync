using Availync.Api.Auth;
using Availync.Api.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Availync.Api.AI;

[ApiController]
[Route("api/ai/search")]
[AllowAnonymous]
[EnableRateLimiting(AuthExtensions.AiRateLimitPolicy)]
public sealed class NlpSearchController : ControllerBase
{
    private readonly INlpSearchService _nlpSearch;
    private readonly ICurrentUser _currentUser;
    private readonly IAiRateLimiter? _rateLimiter;

    public NlpSearchController(
        INlpSearchService nlpSearch,
        ICurrentUser? currentUser = null,
        IAiRateLimiter? rateLimiter = null)
    {
        _nlpSearch = nlpSearch;
        _currentUser = currentUser ?? new NullCurrentUser();
        _rateLimiter = rateLimiter;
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

        var ip = HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var decision = _rateLimiter?.TryAcquire(_currentUser.UserId, ip);
        if (decision is { Allowed: false })
        {
            Response.Headers.RetryAfter = decision.RetryAfterSeconds.ToString();
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = decision.Reason });
        }

        using var _ = decision?.ConcurrencyLease;
        var accountKey = _currentUser.UserId is int uid ? $"user:{uid}" : $"ip:{ip}";
        var enriched = request with { AccountKey = accountKey };
        var result = await _nlpSearch.ProcessAsync(enriched, ct);
        return Ok(result);
    }

    private sealed class NullCurrentUser : ICurrentUser
    {
        public int? UserId => null;
        public string? Email => null;
        public bool IsAuthenticated => false;
        public IEnumerable<string> Roles => Array.Empty<string>();
        public int RequireUserId() => throw new UnauthorizedAccessException();
    }
}

[ApiController]
[Route("api/ai/assistant")]
[AllowAnonymous]
[EnableRateLimiting(AuthExtensions.AiRateLimitPolicy)]
public sealed class AssistantController : ControllerBase
{
    private const string GuestCookieName = "availync.ai.guest";
    private const string GuestCookiePurpose = "Availync.AiGuestSession.v1";

    private readonly IAvailyncAssistantService _assistant;
    private readonly ICurrentUser _currentUser;
    private readonly IAiRateLimiter? _rateLimiter;
    private readonly IDataProtector? _guestProtector;

    public AssistantController(
        IAvailyncAssistantService assistant,
        ICurrentUser currentUser,
        IAiRateLimiter? rateLimiter = null,
        IDataProtectionProvider? dataProtection = null)
    {
        _assistant = assistant;
        _currentUser = currentUser;
        _rateLimiter = rateLimiter;
        _guestProtector = dataProtection?.CreateProtector(GuestCookiePurpose);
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

        var ip = HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var decision = _rateLimiter?.TryAcquire(_currentUser.UserId, ip);
        if (decision is { Allowed: false })
        {
            Response.Headers.RetryAfter = decision.RetryAfterSeconds.ToString();
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = decision.Reason });
        }

        using var _ = decision?.ConcurrencyLease;
        var ownerKey = ResolveOwnerKey(request.GuestSessionId, createIfMissing: true)!;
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

        var ownerKey = ResolveOwnerKey(guestSessionId, createIfMissing: false);
        if (ownerKey is null)
            return Ok(new AssistantHistoryResponse(conversationId, Array.Empty<AssistantTurnDto>()));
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

        var ownerKey = ResolveOwnerKey(guestSessionId, createIfMissing: false);
        if (ownerKey is null)
            return Ok(new { conversationId, cleared = false });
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

    private string? ResolveOwnerKey(string? guestSessionId, bool createIfMissing)
    {
        if (_currentUser.UserId is int uid)
            return $"user:{uid}";

        if (_guestProtector is not null)
        {
            var rawCookie = Request?.Cookies?[GuestCookieName];
            if (!string.IsNullOrWhiteSpace(rawCookie))
            {
                try
                {
                    var verifiedId = _guestProtector.Unprotect(rawCookie);
                    if (!string.IsNullOrWhiteSpace(verifiedId) && verifiedId.Length <= 64)
                        return $"guest:{verifiedId}";
                }
                catch
                {
                }
            }

            if (!createIfMissing)
                return null;

            var issuedId = Guid.NewGuid().ToString("N");
            Response?.Cookies?.Append(GuestCookieName, _guestProtector.Protect(issuedId), new CookieOptions
            {
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                Secure = Request?.IsHttps ?? false,
                Path = "/api/ai/assistant",
                Expires = DateTimeOffset.UtcNow.AddDays(7)
            });
            return $"guest:{issuedId}";
        }

        var headerGuest = Request?.Headers["X-Availync-Guest-Id"].FirstOrDefault();
        var candidate = !string.IsNullOrWhiteSpace(guestSessionId) ? guestSessionId.Trim() : headerGuest?.Trim();
        if (!string.IsNullOrWhiteSpace(candidate) && candidate.Length <= 64)
            return $"guest:{candidate}";

        if (!createIfMissing)
            return null;

        return $"guest:{Guid.NewGuid():N}";
    }
}

[ApiController]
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
        var report = await _healthService.GetPublicStatusAsync(ct);
        return Ok(report);
    }
}

[ApiController]
[Route("api/admin/ai")]
[Authorize(Policy = AuthPolicies.Admin)]
public sealed class AdminAiController(
    AiHealthService healthService,
    IAiUsageTracker usageTracker,
    LlmProviderResolver resolver,
    ICurrentUser currentUser,
    IAiRuntimeSettingsStore? runtimeSettingsStore = null,
    IAdminAuditService? auditService = null) : ControllerBase
{
    [HttpGet("status")]
    public async Task<IActionResult> GetStatus(CancellationToken ct)
    {
        await usageTracker.EnsureHydratedAsync(ct);
        var health = await healthService.GetStatusAsync(ct);
        var usage = usageTracker.GetSnapshot();
        return Ok(new { health, usage });
    }

    [HttpGet("usage")]
    public async Task<IActionResult> GetUsage(CancellationToken ct)
    {
        await usageTracker.EnsureHydratedAsync(ct);
        return Ok(usageTracker.GetSnapshot());
    }

    [HttpPost("config")]
    public async Task<IActionResult> UpdateRoutingConfig(
        [FromBody] UpdateAiRoutingRequest? request,
        CancellationToken ct)
    {
        if (request is null)
            return BadRequest(new { error = "Configuration payload is required." });

        try
        {
            await usageTracker.EnsureHydratedAsync(ct);
            var current = usageTracker.GetSnapshot();
            var settings = new AiRuntimeSettings(
                request.PreferredProvider ?? resolver.EffectivePreferredProvider,
                request.AutoFallbackEnabled ?? resolver.EffectiveAutoFallbackEnabled,
                request.DailyTokenBudget ?? current.BudgetConfig.DailyTokenBudget,
                request.MonthlyTokenBudget ?? current.BudgetConfig.MonthlyTokenBudget,
                request.DailySpendLimitUsd ?? current.BudgetConfig.DailySpendLimitUsd,
                request.MonthlySpendLimitUsd ?? current.BudgetConfig.MonthlySpendLimitUsd,
                request.WarningThresholdPercent ?? current.BudgetConfig.WarningThresholdPercent,
                request.HardStopOnBudgetExceeded ?? current.BudgetConfig.HardStopOnBudgetExceeded);

            SqlAiRuntimeSettingsStore.Validate(settings);
            if (runtimeSettingsStore is not null)
                await runtimeSettingsStore.SaveAsync(settings, currentUser.RequireUserId(), ct);

            resolver.SetRuntimeRouting(request.PreferredProvider, request.AutoFallbackEnabled);
            usageTracker.UpdateRuntimeBudget(
                request.DailyTokenBudget,
                request.MonthlyTokenBudget,
                request.DailySpendLimitUsd,
                request.MonthlySpendLimitUsd,
                request.WarningThresholdPercent,
                request.HardStopOnBudgetExceeded);

            var snap = usageTracker.GetSnapshot();
            if (auditService is not null)
            {
                await auditService.LogAsync(
                    currentUser.RequireUserId(),
                    "AiRoutingUpdated",
                    "AI",
                    null,
                    $"PreferredProvider={resolver.EffectivePreferredProvider}, AutoFallback={resolver.EffectiveAutoFallbackEnabled}, DailyTokenBudget={snap.BudgetConfig.DailyTokenBudget}, DailySpendLimitUsd={snap.BudgetConfig.DailySpendLimitUsd}.",
                    ct);
            }

            return Ok(new
            {
                preferredProvider = resolver.EffectivePreferredProvider,
                autoFallbackEnabled = resolver.EffectiveAutoFallbackEnabled,
                budgetConfig = snap.BudgetConfig
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    public sealed record UpdateAiRoutingRequest(
        string? PreferredProvider = null,
        bool? AutoFallbackEnabled = null,
        long? DailyTokenBudget = null,
        long? MonthlyTokenBudget = null,
        decimal? DailySpendLimitUsd = null,
        decimal? MonthlySpendLimitUsd = null,
        int? WarningThresholdPercent = null,
        bool? HardStopOnBudgetExceeded = null);
}

// Exposes CSRF-protected NLP search, cookie-bound guest assistant chat, AI health, and admin AI routing endpoints.
