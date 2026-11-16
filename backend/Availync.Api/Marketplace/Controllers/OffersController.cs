using Availync.Api.Marketplace.Common;
using Availync.Data.Marketplace;
using Availync.Data.Marketplace.StateMachines;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Marketplace.Controllers;

[ApiController]
[Authorize(Policy = "VerifiedActiveUser")]
public class OffersController : ControllerBase
{
    private readonly IMarketplaceRepository _repository;
    private readonly ICurrentUser _currentUser;

    public OffersController(IMarketplaceRepository repository, ICurrentUser currentUser)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
    }

    /// <summary>
    /// Creates an initial offer on an open service request.
    /// Only the assigned provider can submit an initial offer.
    /// </summary>
    [HttpPost("api/requests/{requestId:int}/offers")]
    public async Task<IActionResult> CreateOffer(int requestId, [FromBody] SubmitOfferApiRequest request, CancellationToken ct)
    {
        if (request == null)
        {
            return BadRequest(new { error = "BadRequest", message = "Offer payload is required." });
        }

        if (request.PriceAmount <= 0)
        {
            return BadRequest(new { error = "ValidationError", message = "Price amount must be greater than zero." });
        }

        if (request.ProposedEndUtc <= request.ProposedStartUtc)
        {
            return BadRequest(new { error = "ValidationError", message = "Proposed end time must be after proposed start time." });
        }

        if (string.IsNullOrWhiteSpace(request.ScopeDescription))
        {
            return BadRequest(new { error = "ValidationError", message = "Scope description is required." });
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

    /// <summary>
    /// Counters an existing pending offer.
    /// Only the OTHER participant (not the offer creator) may counter.
    /// </summary>
    [HttpPost("api/offers/{id:int}/counter")]
    public async Task<IActionResult> CounterOffer(int id, [FromBody] SubmitOfferApiRequest request, CancellationToken ct)
    {
        if (request == null)
        {
            return BadRequest(new { error = "BadRequest", message = "Counter-offer payload is required." });
        }

        if (request.PriceAmount <= 0)
        {
            return BadRequest(new { error = "ValidationError", message = "Price amount must be greater than zero." });
        }

        if (request.ProposedEndUtc <= request.ProposedStartUtc)
        {
            return BadRequest(new { error = "ValidationError", message = "Proposed end time must be after proposed start time." });
        }

        if (string.IsNullOrWhiteSpace(request.ScopeDescription))
        {
            return BadRequest(new { error = "ValidationError", message = "Scope description is required." });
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

    /// <summary>
    /// Accepts a pending offer and transitions it into a booked Job atomically.
    /// Strictly adheres to the Provider -> Request -> Offer lock hierarchy.
    /// Returns 409 on double-booking or concurrent state conflict.
    /// </summary>
    [HttpPost("api/offers/{id:int}/accept")]
    public async Task<IActionResult> AcceptOffer(int id, CancellationToken ct)
    {
        int actingUserId = _currentUser.RequireUserId();

        try
        {
            int jobId = await _repository.AcceptOfferAsync(id, actingUserId, ct);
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

    /// <summary>
    /// Rejects a pending offer. If no other pending offer exists, the request reverts to Open.
    /// Only the recipient of the offer may reject it.
    /// </summary>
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

    /// <summary>
    /// Withdraws a pending offer. If withdrawn, the request reverts to Open.
    /// Only the creator of the offer may withdraw it.
    /// </summary>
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
}

public record SubmitOfferApiRequest(
    decimal PriceAmount,
    DateTime ProposedStartUtc,
    DateTime ProposedEndUtc,
    string ScopeDescription
);
