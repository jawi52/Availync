using Availync.Api.Auth;
using Availync.Data.Marketplace;
using Availync.Data.Marketplace.StateMachines;
using Availync.Core.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Marketplace.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "VerifiedActiveUser")]
public class JobsController : ControllerBase
{
    private readonly IMarketplaceRepository _repository;
    private readonly ICurrentUser _currentUser;

    public JobsController(IMarketplaceRepository repository, ICurrentUser currentUser)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
    }

    /// <summary>
    /// Lists jobs in which the authenticated user is either the customer or assigned provider.
    /// The caller's identity is taken from the authenticated session, never from query parameters.
    /// </summary>
    [HttpGet("my-jobs")]
    public async Task<IActionResult> GetMyJobs(
        [FromQuery] JobStatus? status = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        int userId = _currentUser.RequireUserId();
        var result = await _repository.GetMyJobsAsync(
            userId,
            status,
            page,
            pageSize,
            ct);

        return Ok(result);
    }

    /// <summary>
    /// Starts a job, transitioning state from 'Accepted' to 'InProgress'.
    /// Only the assigned provider can start the job.
    /// Appends an audit entry to JobStatusHistory.
    /// </summary>
    [HttpPost("{id:int}/start")]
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

    /// <summary>
    /// Completes a job, transitioning state from 'InProgress' to 'Completed'.
    /// Only the assigned provider can complete the job.
    /// Appends an audit entry to JobStatusHistory.
    /// </summary>
    [HttpPost("{id:int}/complete")]
    public async Task<IActionResult> CompleteJob(int id, CancellationToken ct)
    {
        int providerUserId = _currentUser.RequireUserId();

        try
        {
            await _repository.CompleteJobAsync(id, providerUserId, ct);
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

    /// <summary>
    /// Cancels an active job (Accepted or InProgress), transitioning it to 'Cancelled'.
    /// Either party (customer or provider) may cancel, but must supply a cancellation reason.
    /// Appends an audit entry to JobStatusHistory.
    /// </summary>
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
}

public record CancelJobApiRequest(
    string Reason
);
