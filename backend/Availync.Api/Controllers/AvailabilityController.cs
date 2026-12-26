using Availync.Api.Auth;
using Availync.Api.Services;
using Availync.Core.Models;
using Availync.Data.Availability;
using Availync.Engine.Availability;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/provider/availability")]
[Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
[Authorize(Policy = AuthPolicies.ProviderOnboarding)]
public sealed class AvailabilityController : ControllerBase
{
    private static readonly TimeSpan MaximumPreviewRange = TimeSpan.FromDays(93);
    private readonly IAvailabilityRepository _repository;
    private readonly ICurrentUser _currentUser;
    private readonly IProviderIndexRefresher _indexRefresher;
    private readonly AvailabilityChecker _checker;

    public AvailabilityController(
        IAvailabilityRepository repository,
        ICurrentUser currentUser,
        IProviderIndexRefresher indexRefresher,
        AvailabilityChecker checker)
    {
        _repository = repository;
        _currentUser = currentUser;
        _indexRefresher = indexRefresher;
        _checker = checker;
    }

    private int ProviderUserId => _currentUser.RequireUserId();

    [HttpGet("rules")]
    public async Task<ActionResult<IReadOnlyList<WeeklyRuleDto>>> GetRules(CancellationToken cancellationToken) =>
        Ok(await _repository.GetRulesAsync(ProviderUserId, cancellationToken));

    [HttpPut("rules")]
    public async Task<IActionResult> ReplaceRules(
        [FromBody] ReplaceWeeklyRulesRequest? request, CancellationToken cancellationToken)
    {
        if (request?.Rules is null)
            return BadRequest(Problem("Rules are required."));

        var validation = AvailabilityRuleMerger.ValidateAndMerge(request.Rules);
        if (validation.Error is not null)
            return BadRequest(Problem(validation.Error));

        try
        {
            await _repository.ReplaceRulesAsync(ProviderUserId, validation.Rules!, cancellationToken);
        }
        catch (ProviderProfileNotFoundException)
        {
            return NotFound(Problem("The authenticated account does not have a provider profile.", StatusCodes.Status404NotFound));
        }
        catch (DuplicateAvailabilityException ex)
        {
            return Conflict(Problem(ex.Message, StatusCodes.Status409Conflict));
        }

        await _indexRefresher.RefreshProviderAsync(ProviderUserId);
        return Ok(validation.Rules);
    }

    [HttpGet("exceptions")]
    public async Task<ActionResult<IReadOnlyList<AvailabilityExceptionDto>>> GetExceptions(
        [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken cancellationToken)
    {
        if (from.HasValue != to.HasValue)
            return BadRequest(Problem("Supply both from and to, or neither."));
        if (from.HasValue && to.HasValue && from.Value >= to.Value)
            return BadRequest(Problem("The from value must be earlier than to."));
        DateTime? fromUtc;
        DateTime? toUtc;
        try
        {
            fromUtc = from.HasValue ? AvailabilityTime.ToUtc(from.Value) : null;
            toUtc = to.HasValue ? AvailabilityTime.ToUtc(to.Value) : null;
        }
        catch (ArgumentException ex)
        {
            return BadRequest(Problem(ex.Message));
        }
        return Ok(await _repository.GetExceptionsAsync(ProviderUserId, fromUtc, toUtc, cancellationToken));
    }

    [HttpPost("exceptions")]
    public async Task<IActionResult> CreateException(
        [FromBody] CreateAvailabilityExceptionRequest? request, CancellationToken cancellationToken)
    {
        if (request is null)
            return BadRequest(Problem("An exception body is required."));
        var error = ValidateException(request);
        if (error is not null)
            return BadRequest(Problem(error));

        try
        {
            var id = await _repository.AddExceptionAsync(ProviderUserId,
                new CreateAvailabilityExceptionCommand(
                    AvailabilityTime.ToUtc(request.StartsAtUtc),
                    AvailabilityTime.ToUtc(request.EndsAtUtc),
                    request.IsAvailable, NormalizeReason(request.Reason)), cancellationToken);
            await _indexRefresher.RefreshProviderAsync(ProviderUserId);
            return StatusCode(StatusCodes.Status201Created, new { exceptionId = id });
        }
        catch (ProviderProfileNotFoundException)
        {
            return NotFound(Problem("The authenticated account does not have a provider profile.", StatusCodes.Status404NotFound));
        }
        catch (DuplicateAvailabilityException ex)
        {
            return Conflict(Problem(ex.Message, StatusCodes.Status409Conflict));
        }
    }

    [HttpDelete("exceptions/{exceptionId:int}")]
    public async Task<IActionResult> DeleteException(int exceptionId, CancellationToken cancellationToken)
    {
        if (exceptionId <= 0)
            return BadRequest(Problem("exceptionId must be a positive integer."));
        if (!await _repository.DeleteExceptionAsync(ProviderUserId, exceptionId, cancellationToken))
            return NotFound(Problem("Availability exception was not found.", StatusCodes.Status404NotFound));
        await _indexRefresher.RefreshProviderAsync(ProviderUserId);
        return NoContent();
    }

    [HttpGet("preview")]
    public async Task<ActionResult<IReadOnlyList<EffectiveAvailabilityIntervalDto>>> Preview(
        [FromQuery] DateTimeOffset from, [FromQuery] DateTimeOffset to, CancellationToken cancellationToken)
    {
        DateTime start;
        DateTime end;
        try
        {
            start = AvailabilityTime.ToUtc(from);
            end = AvailabilityTime.ToUtc(to);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(Problem(ex.Message));
        }
        if (start >= end)
            return BadRequest(Problem("from must be earlier than to."));
        if (end - start > MaximumPreviewRange)
            return BadRequest(Problem("Preview range cannot exceed 93 days."));

        var schedule = await _repository.GetAvailabilityAsync(ProviderUserId, start, end, cancellationToken);
        if (schedule is null)
            return NotFound(Problem("The authenticated account does not have a provider profile.", StatusCodes.Status404NotFound));

        var provider = new Provider
        {
            Id = ProviderUserId,
            WeeklyRules = schedule.WeeklyRules.Select(r => new WeeklyAvailabilityRule(r.DayOfWeek, r.StartMinute, r.EndMinute)).ToList(),
            Exceptions = schedule.Exceptions.Select(e => new AvailabilityException(
                DateTime.SpecifyKind(e.StartsAtUtc, DateTimeKind.Utc),
                DateTime.SpecifyKind(e.EndsAtUtc, DateTimeKind.Utc), e.IsAvailable)).ToList(),
            BookedJobs = (schedule.BookedJobs ?? Array.Empty<BookedJobIntervalDto>())
                .Select(b => new TimeInterval(
                    DateTime.SpecifyKind(b.StartsAtUtc, DateTimeKind.Utc),
                    DateTime.SpecifyKind(b.EndsAtUtc, DateTimeKind.Utc)))
                .ToList()
        };

        var intervals = _checker.GetEffectiveAvailabilityIntervals(provider, start, end)
            .Select(i => new EffectiveAvailabilityIntervalDto(i.Start, i.End)).ToList();
        return Ok(intervals);
    }

    private static string? ValidateException(CreateAvailabilityExceptionRequest request)
    {
        DateTime start;
        DateTime end;
        try
        {
            start = AvailabilityTime.ToUtc(request.StartsAtUtc);
            end = AvailabilityTime.ToUtc(request.EndsAtUtc);
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
        if (start >= end)
            return "startsAtUtc must be earlier than endsAtUtc.";
        if (request.Reason?.Length > 200)
            return "reason cannot exceed 200 characters.";
        return null;
    }

    private static string? NormalizeReason(string? reason) => string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
    private static ProblemDetails Problem(string detail, int status = StatusCodes.Status400BadRequest) => new()
    {
        Status = status,
        Title = "Availability request failed",
        Detail = detail
    };
}

public sealed record ReplaceWeeklyRulesRequest(IReadOnlyList<WeeklyRuleDto>? Rules);
public sealed record CreateAvailabilityExceptionRequest(
    DateTimeOffset StartsAtUtc, DateTimeOffset EndsAtUtc, bool IsAvailable, string? Reason);

// Manages provider weekly rules, exceptions, and effective availability previews that account for booked jobs.
