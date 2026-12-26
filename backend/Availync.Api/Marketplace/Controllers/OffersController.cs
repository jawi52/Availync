using Availync.Api.Auth;
using Availync.Api.Services;
using Availync.Data.Marketplace;
using Availync.Data.Marketplace.StateMachines;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Marketplace.Controllers;

[ApiController]
[Authorize(Policy = "VerifiedActiveUser")]
public class OffersController : ControllerBase
{
    private const decimal MaxPriceAmount = 10_000_000m;
    private const int MaxScopeLength = 2000;

    private readonly IMarketplaceRepository _repository;
    private readonly ICurrentUser _currentUser;
    private readonly IProviderIndexRefresher? _indexRefresher;
    private readonly ILogger<OffersController>? _logger;

    public OffersController(
        IMarketplaceRepository repository,
        ICurrentUser currentUser,
        IProviderIndexRefresher? indexRefresher = null,
        ILogger<OffersController>? logger = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _indexRefresher = indexRefresher;
        _logger = logger;
    }

    [HttpPost("api/requests/{requestId:int}/offers")]
    [Authorize(Policy = AuthPolicies.Provider)]
    public async Task<IActionResult> CreateOffer(int requestId, [FromBody] SubmitOfferApiRequest request, CancellationToken ct)
    {
        var offerValidation = ValidateOfferPayload(request);
        if (offerValidation is not null)
        {
            return BadRequest(new { error = "ValidationError", message = offerValidation });
        }

        int actingUserId = _currentUser.RequireUserId();

        var command = new CreateOfferCommand(
            RequestId: requestId,
            OfferedByUserId: actingUserId,
            PriceAmount: request.PriceAmount,
            ProposedStartUtc: request.ProposedStartUtc,
            ProposedEndUtc: request.ProposedEndUtc,
            ScopeDescription: request.ScopeDescription.Trim()
        );

        try
        {
            int offerId = await _repository.CreateOfferAsync(command, ct);
            return StatusCode(201, new
            {
                offerId,
                requestId,
                status = "Pending",
                message = "Offer submitted successfully."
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

    [HttpPost("api/offers/{id:int}/counter")]
    public async Task<IActionResult> CounterOffer(int id, [FromBody] SubmitOfferApiRequest request, CancellationToken ct)
    {
        var offerValidation = ValidateOfferPayload(request);
        if (offerValidation is not null)
        {
            return BadRequest(new { error = "ValidationError", message = offerValidation });
        }

        int actingUserId = _currentUser.RequireUserId();

        var command = new CounterOfferCommand(
            ParentOfferId: id,
            OfferedByUserId: actingUserId,
            PriceAmount: request.PriceAmount,
            ProposedStartUtc: request.ProposedStartUtc,
            ProposedEndUtc: request.ProposedEndUtc,
            ScopeDescription: request.ScopeDescription.Trim()
        );

        try
        {
            int counterOfferId = await _repository.CounterOfferAsync(command, ct);
            return StatusCode(201, new
            {
                offerId = counterOfferId,
                parentOfferId = id,
                status = "Pending",
                message = "Counter-offer submitted successfully."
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
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = "InvalidOperation", message = ex.Message });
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

    [HttpPost("api/offers/{id:int}/accept")]
    public async Task<IActionResult> AcceptOffer(int id, CancellationToken ct)
    {
        int actingUserId = _currentUser.RequireUserId();

        try
        {
            int jobId = await _repository.AcceptOfferAsync(id, actingUserId, ct);
            await TryRefreshProviderForJobAsync(jobId, ct);
            return Ok(new
            {
                jobId,
                status = "Accepted",
                message = "Offer accepted and job booked successfully."
            });
        }
        catch (DoubleBookingException ex)
        {
            return Conflict(new { error = "DoubleBooking", message = ex.Message });
        }
        catch (ConcurrencyConflictException ex)
        {
            return Conflict(new { error = "ConcurrencyConflict", message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
        catch (IllegalTransitionException ex)
        {
            return BadRequest(new { error = "IllegalTransition", message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = "InvalidOperation", message = ex.Message });
        }
        catch (MarketplaceException ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
                                              ex.Message.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
    }

    [HttpPost("api/offers/{id:int}/reject")]
    public async Task<IActionResult> RejectOffer(int id, CancellationToken ct)
    {
        int actingUserId = _currentUser.RequireUserId();

        try
        {
            await _repository.RejectOfferAsync(id, actingUserId, ct);
            return Ok(new { message = $"Offer #{id} has been rejected." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
        catch (IllegalTransitionException ex)
        {
            return BadRequest(new { error = "IllegalTransition", message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = "InvalidOperation", message = ex.Message });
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

    [HttpPost("api/offers/{id:int}/withdraw")]
    public async Task<IActionResult> WithdrawOffer(int id, CancellationToken ct)
    {
        int actingUserId = _currentUser.RequireUserId();

        try
        {
            await _repository.WithdrawOfferAsync(id, actingUserId, ct);
            return Ok(new { message = $"Offer #{id} has been withdrawn." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
        catch (IllegalTransitionException ex)
        {
            return BadRequest(new { error = "IllegalTransition", message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = "InvalidOperation", message = ex.Message });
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
    private static string? ValidateOfferPayload(SubmitOfferApiRequest? request)
    {
        if (request is null)
            return "Offer payload is required.";
        if (request.PriceAmount <= 0 || request.PriceAmount > MaxPriceAmount)
            return $"Price amount must be greater than zero and at most {MaxPriceAmount:N0}.";
        if (request.ProposedStartUtc < DateTime.UtcNow.AddMinutes(-5))
            return "Proposed start time cannot be in the past.";
        if (request.ProposedEndUtc <= request.ProposedStartUtc)
            return "Proposed end time must be after proposed start time.";
        if (string.IsNullOrWhiteSpace(request.ScopeDescription))
            return "Scope description is required.";
        if (request.ScopeDescription.Trim().Length > MaxScopeLength)
            return $"Scope description cannot exceed {MaxScopeLength} characters.";
        return null;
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
            _logger?.LogWarning(ex, "Provider index refresh failed after accepting offer for JobId={JobId}.", jobId);
        }
    }
}

public record SubmitOfferApiRequest(
    decimal PriceAmount,
    DateTime ProposedStartUtc,
    DateTime ProposedEndUtc,
    string ScopeDescription
);

// Validates and handles offer creation, counter-offers, rejections, withdrawals, and acceptance with index refreshes.
