using Availync.Api.Auth;
using Availync.Api.Services;
using Availync.Core.Models;
using Availync.Data.Marketplace;
using Availync.Data.Marketplace.StateMachines;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Marketplace.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
public class InspectionsController : ControllerBase
{
    private const decimal MaxAmount = 10_000_000m;
    private const int MaxScopeLength = 1000;
    private const int MaxReasonLength = 300;

    private readonly IMarketplaceRepository _repository;
    private readonly ICurrentUser _currentUser;
    private readonly IProviderIndexRefresher? _indexRefresher;
    private readonly ILogger<InspectionsController>? _logger;

    public InspectionsController(
        IMarketplaceRepository repository,
        ICurrentUser currentUser,
        IProviderIndexRefresher? indexRefresher = null,
        ILogger<InspectionsController>? logger = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _indexRefresher = indexRefresher;
        _logger = logger;
    }

    [HttpPost("api/requests/{requestId:int}/inspections")]
    [Authorize(Policy = AuthPolicies.Provider)]
    public async Task<IActionResult> CreateInspection(
        int requestId,
        [FromBody] CreateInspectionApiRequest request,
        CancellationToken ct)
    {
        var validationError = ValidateInspectionProposal(request);
        if (validationError is not null)
        {
            return BadRequest(new { error = "ValidationError", message = validationError });
        }

        int providerUserId = _currentUser.RequireUserId();
        var command = new CreateInspectionCommand(
            RequestId: requestId,
            ProviderUserId: providerUserId,
            FeeAmount: request.FeeAmount,
            ProposedStartUtc: DateTime.SpecifyKind(request.ProposedStartUtc, DateTimeKind.Utc),
            ProposedEndUtc: DateTime.SpecifyKind(request.ProposedEndUtc, DateTimeKind.Utc),
            ScopeDescription: request.ScopeDescription.Trim()
        );

        try
        {
            int inspectionId = await _repository.CreateInspectionAsync(command, ct);
            return StatusCode(201, new
            {
                inspectionId,
                requestId,
                status = "Pending",
                message = "Paid inspection proposal sent successfully."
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
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = "ValidationError", message = ex.Message });
        }
        catch (MarketplaceException ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
    }

    [HttpGet("api/inspections/my")]
    public async Task<IActionResult> GetMyInspections(
        [FromQuery] InspectionStatus? status = null,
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
        var result = await _repository.GetMyInspectionsAsync(
            userId,
            status,
            page,
            pageSize,
            normalizedRole,
            ct);

        return Ok(result);
    }

    [HttpGet("api/inspections/{id:int}")]
    public async Task<IActionResult> GetInspectionDetail(int id, CancellationToken ct)
    {
        int userId = _currentUser.RequireUserId();
        try
        {
            var detail = await _repository.GetInspectionDetailsAsync(id, userId, ct);
            if (detail is null)
            {
                return NotFound(new { error = "NotFound", message = "Inspection not found." });
            }

            return Ok(detail);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
    }

    [HttpPost("api/inspections/{id:int}/accept")]
    public async Task<IActionResult> AcceptInspection(int id, CancellationToken ct)
    {
        int customerUserId = _currentUser.RequireUserId();
        try
        {
            await _repository.AcceptInspectionAsync(id, customerUserId, ct);
            await TryRefreshProviderForInspectionAsync(id, ct);
            return Ok(new
            {
                inspectionId = id,
                status = "Accepted",
                message = "Inspection accepted and scheduled successfully."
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
        catch (MarketplaceException ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
    }

    [HttpPost("api/inspections/{id:int}/reject")]
    public async Task<IActionResult> RejectInspection(int id, CancellationToken ct)
    {
        int customerUserId = _currentUser.RequireUserId();
        try
        {
            await _repository.RejectInspectionAsync(id, customerUserId, ct);
            return Ok(new
            {
                inspectionId = id,
                status = "Rejected",
                message = "Inspection proposal declined."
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

    [HttpPost("api/inspections/{id:int}/cancel")]
    public async Task<IActionResult> CancelInspection(
        int id,
        [FromBody] CancelInspectionApiRequest request,
        CancellationToken ct)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Reason))
        {
            return BadRequest(new { error = "ValidationError", message = "A valid cancellation reason must be provided." });
        }

        string reason = request.Reason.Trim();
        if (reason.Length > MaxReasonLength)
        {
            return BadRequest(new { error = "ValidationError", message = $"Cancellation reason cannot exceed {MaxReasonLength} characters." });
        }

        int actingUserId = _currentUser.RequireUserId();
        try
        {
            await _repository.CancelInspectionAsync(id, actingUserId, reason, ct);
            await TryRefreshProviderForInspectionAsync(id, ct);
            return Ok(new
            {
                inspectionId = id,
                status = "Cancelled",
                message = "Inspection has been cancelled."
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

    [HttpPost("api/inspections/{id:int}/start")]
    [Authorize(Policy = AuthPolicies.Provider)]
    public async Task<IActionResult> StartInspection(int id, CancellationToken ct)
    {
        int providerUserId = _currentUser.RequireUserId();
        try
        {
            await _repository.StartInspectionAsync(id, providerUserId, ct);
            return Ok(new
            {
                inspectionId = id,
                status = "InProgress",
                message = "Inspection has been started."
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

    [HttpPost("api/inspections/{id:int}/complete")]
    [Authorize(Policy = AuthPolicies.Provider)]
    public async Task<IActionResult> CompleteInspection(int id, CancellationToken ct)
    {
        int providerUserId = _currentUser.RequireUserId();
        try
        {
            await _repository.CompleteInspectionAsync(id, providerUserId, ct);
            await TryRefreshProviderAsync(providerUserId, id);
            return Ok(new
            {
                inspectionId = id,
                status = "Completed",
                message = "Inspection completed. You can now send the final job offer."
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

    [HttpPost("api/inspections/{id:int}/final-offer")]
    [Authorize(Policy = AuthPolicies.Provider)]
    public async Task<IActionResult> CreateFinalOffer(
        int id,
        [FromBody] CreateFinalOfferApiRequest request,
        CancellationToken ct)
    {
        var validationError = ValidateFinalOffer(request);
        if (validationError is not null)
        {
            return BadRequest(new { error = "ValidationError", message = validationError });
        }

        int providerUserId = _currentUser.RequireUserId();
        var command = new CreateFinalOfferFromInspectionCommand(
            InspectionId: id,
            ProviderUserId: providerUserId,
            OriginalServicePrice: request.OriginalServicePrice,
            CreditInspectionFee: request.CreditInspectionFee,
            ProposedStartUtc: DateTime.SpecifyKind(request.ProposedStartUtc, DateTimeKind.Utc),
            ProposedEndUtc: DateTime.SpecifyKind(request.ProposedEndUtc, DateTimeKind.Utc),
            ScopeDescription: request.ScopeDescription.Trim()
        );

        try
        {
            int offerId = await _repository.CreateFinalOfferFromInspectionAsync(command, ct);
            return StatusCode(201, new
            {
                offerId,
                inspectionId = id,
                status = "Pending",
                message = "Final job offer sent successfully."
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
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = "ValidationError", message = ex.Message });
        }
        catch (MarketplaceException ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
    }

    private static string? ValidateInspectionProposal(CreateInspectionApiRequest? request)
    {
        if (request is null)
            return "Inspection proposal payload is required.";
        if (request.FeeAmount <= 0 || request.FeeAmount > MaxAmount)
            return $"Inspection fee must be greater than zero and at most {MaxAmount:N0}.";
        if (request.ProposedStartUtc < DateTime.UtcNow.AddMinutes(-5))
            return "Proposed inspection start time cannot be in the past.";
        if (request.ProposedEndUtc <= request.ProposedStartUtc)
            return "Proposed inspection end time must be after start time.";
        if (string.IsNullOrWhiteSpace(request.ScopeDescription))
            return "Inspection scope description is required.";
        if (request.ScopeDescription.Trim().Length > MaxScopeLength)
            return $"Inspection scope description cannot exceed {MaxScopeLength} characters.";
        return null;
    }

    private static string? ValidateFinalOffer(CreateFinalOfferApiRequest? request)
    {
        if (request is null)
            return "Final offer payload is required.";
        if (request.OriginalServicePrice <= 0 || request.OriginalServicePrice > MaxAmount)
            return $"Original service price must be greater than zero and at most {MaxAmount:N0}.";
        if (request.ProposedStartUtc < DateTime.UtcNow.AddMinutes(-5))
            return "Proposed start time cannot be in the past.";
        if (request.ProposedEndUtc <= request.ProposedStartUtc)
            return "Proposed end time must be after start time.";
        if (string.IsNullOrWhiteSpace(request.ScopeDescription))
            return "Scope description is required.";
        if (request.ScopeDescription.Trim().Length > MaxScopeLength)
            return $"Scope description cannot exceed {MaxScopeLength} characters.";
        return null;
    }

    private async Task TryRefreshProviderAsync(int providerUserId, int inspectionId)
    {
        if (_indexRefresher is null)
            return;
        try
        {
            await _indexRefresher.RefreshProviderAsync(providerUserId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "Provider index refresh failed for ProviderUserId={ProviderUserId}, InspectionId={InspectionId}.", providerUserId, inspectionId);
        }
    }

    private async Task TryRefreshProviderForInspectionAsync(int inspectionId, CancellationToken ct)
    {
        if (_indexRefresher is null)
            return;
        try
        {
            var providerUserId = await _repository.GetInspectionProviderUserIdAsync(inspectionId, ct);
            if (providerUserId.HasValue)
                await _indexRefresher.RefreshProviderAsync(providerUserId.Value);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "Provider index refresh failed for InspectionId={InspectionId}.", inspectionId);
        }
    }
}

public record CreateInspectionApiRequest(
    decimal FeeAmount,
    DateTime ProposedStartUtc,
    DateTime ProposedEndUtc,
    string ScopeDescription
);

public record CancelInspectionApiRequest(
    string Reason
);

public record CreateFinalOfferApiRequest(
    decimal OriginalServicePrice,
    bool CreditInspectionFee,
    DateTime ProposedStartUtc,
    DateTime ProposedEndUtc,
    string ScopeDescription
);

// Exposes authenticated endpoints for the two-stage paid inspection and linked final-offer workflow.
