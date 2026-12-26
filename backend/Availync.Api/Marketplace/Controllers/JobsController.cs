using Availync.Api.Auth;
using Availync.Api.Hubs;
using Availync.Api.Services;
using Availync.Data;
using Availync.Data.Marketplace;
using Availync.Data.Marketplace.StateMachines;
using Availync.Core.Models;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Availync.Api.Marketplace.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "VerifiedActiveUser")]
public class JobsController : ControllerBase
{
    private readonly IMarketplaceRepository _repository;
    private readonly ICurrentUser _currentUser;
    private readonly ISqlConnectionFactory? _connectionFactory;
    private readonly IHubContext<ChatHub>? _chatHub;
    private readonly IProviderIndexRefresher? _indexRefresher;
    private readonly ILogger<JobsController>? _logger;

    public JobsController(
        IMarketplaceRepository repository,
        ICurrentUser currentUser,
        ISqlConnectionFactory? connectionFactory = null,
        IHubContext<ChatHub>? chatHub = null,
        IProviderIndexRefresher? indexRefresher = null,
        ILogger<JobsController>? logger = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _connectionFactory = connectionFactory;
        _chatHub = chatHub;
        _indexRefresher = indexRefresher;
        _logger = logger;
    }

    [HttpGet("my-jobs")]
    public async Task<IActionResult> GetMyJobs(
        [FromQuery] JobStatus? status = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? role = null,
        CancellationToken ct = default)
    {
        string? normalizedRole = null;
        if (!string.IsNullOrWhiteSpace(role))
        {
            normalizedRole = role.Trim().ToLowerInvariant();
            if (normalizedRole is not ("customer" or "provider"))
            {
                return BadRequest(new
                {
                    error = "ValidationError",
                    message = "Invalid role filter. Allowed values are 'customer' or 'provider'."
                });
            }
        }

        int userId = _currentUser.RequireUserId();
        var result = await _repository.GetMyJobsAsync(
            userId,
            status,
            page,
            pageSize,
            normalizedRole,
            ct);

        return Ok(result);
    }

    [HttpPost("{id:int}/start")]
    [Authorize(Policy = AuthPolicies.Provider)]
    public async Task<IActionResult> StartJob(int id, CancellationToken ct)
    {
        int providerUserId = _currentUser.RequireUserId();

        try
        {
            await _repository.StartJobAsync(id, providerUserId, ct);
            return Ok(new
            {
                jobId = id,
                status = "InProgress",
                message = "Job has been started successfully."
            });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
        catch (IllegalTransitionException ex)
        {
            return BadRequest(new { error = "IllegalTransition", message = ex.Message });
        }
        catch (ConcurrencyConflictException ex)
        {
            return Conflict(new { error = "ConcurrencyConflict", message = ex.Message });
        }
        catch (MarketplaceException ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
    }

    [HttpPost("{id:int}/complete")]
    [Authorize(Policy = AuthPolicies.Provider)]
    public async Task<IActionResult> CompleteJob(int id, CancellationToken ct)
    {
        int providerUserId = _currentUser.RequireUserId();

        try
        {
            await _repository.CompleteJobAsync(id, providerUserId, ct);
            await TryRefreshProviderAsync(providerUserId, id);

            if (_connectionFactory != null && _chatHub != null)
            {
                await using var conn = _connectionFactory.Create();
                await conn.OpenAsync(ct);
                var cleared = await conn.QuerySingleOrDefaultAsync<ClearedConvBroadcastRow>(
                    @"SELECT conversation_id AS ConversationId, customer_user_id AS CustomerUserId, provider_user_id AS ProviderUserId, cleared_at_utc AS ClearedAtUtc
                      FROM Conversations WHERE job_id = @JobId AND status = 'Cleared';",
                    new { JobId = id });

                if (cleared != null)
                {
                    var payload = new
                    {
                        cleared.ConversationId,
                        jobId = id,
                        cleared.ClearedAtUtc,
                        reason = "JobCompleted"
                    };

                    await _chatHub.Clients.Group(ChatHub.UserGroup(cleared.CustomerUserId))
                        .SendAsync("ConversationCleared", payload, ct);
                    await _chatHub.Clients.Group(ChatHub.UserGroup(cleared.ProviderUserId))
                        .SendAsync("ConversationCleared", payload, ct);
                }
            }

            return Ok(new
            {
                jobId = id,
                status = "Completed",
                message = "Job has been completed successfully."
            });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
        catch (IllegalTransitionException ex)
        {
            return BadRequest(new { error = "IllegalTransition", message = ex.Message });
        }
        catch (ConcurrencyConflictException ex)
        {
            return Conflict(new { error = "ConcurrencyConflict", message = ex.Message });
        }
        catch (MarketplaceException ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
    }

    [HttpPost("{id:int}/cancel")]
    public async Task<IActionResult> CancelJob(int id, [FromBody] CancelJobApiRequest request, CancellationToken ct)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Reason))
        {
            return BadRequest(new { error = "ValidationError", message = "A valid cancellation reason must be provided." });
        }

        int actingUserId = _currentUser.RequireUserId();

        try
        {
            await _repository.CancelJobAsync(id, actingUserId, request.Reason.Trim(), ct);
            await TryRefreshProviderForJobAsync(id, ct);
            return Ok(new
            {
                jobId = id,
                status = "Cancelled",
                message = "Job has been cancelled."
            });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
        catch (IllegalTransitionException ex)
        {
            return BadRequest(new { error = "IllegalTransition", message = ex.Message });
        }
        catch (ConcurrencyConflictException ex)
        {
            return Conflict(new { error = "ConcurrencyConflict", message = ex.Message });
        }
        catch (MarketplaceException ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
    }
    private async Task TryRefreshProviderAsync(int providerUserId, int jobId)
    {
        if (_indexRefresher is null)
            return;
        try
        {
            await _indexRefresher.RefreshProviderAsync(providerUserId);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Provider index refresh failed for ProviderUserId={ProviderUserId}, JobId={JobId}.", providerUserId, jobId);
        }
    }

    private async Task TryRefreshProviderForJobAsync(int jobId, CancellationToken ct)
    {
        if (_indexRefresher is null)
            return;
        try
        {
            var providerUserId = await _repository.GetJobProviderUserIdAsync(jobId, ct);
            if (providerUserId.HasValue)
                await _indexRefresher.RefreshProviderAsync(providerUserId.Value);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "Provider index refresh failed after job cancellation for JobId={JobId}.", jobId);
        }
    }
}

public record CancelJobApiRequest(
    string Reason
);

internal sealed class ClearedConvBroadcastRow
{
    public int ConversationId { get; set; }
    public int CustomerUserId { get; set; }
    public int ProviderUserId { get; set; }
    public DateTime ClearedAtUtc { get; set; }
}

// Lists role-scoped jobs and drives start, complete, and cancel transitions with index refreshes and chat clearing.
