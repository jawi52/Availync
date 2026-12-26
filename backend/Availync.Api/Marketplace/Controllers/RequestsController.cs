using Availync.Api.Auth;
using Availync.Data.Marketplace;
using Availync.Data.Marketplace.StateMachines;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Marketplace.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "VerifiedActiveUser")]
public class RequestsController : ControllerBase
{
    private readonly IMarketplaceRepository _repository;
    private readonly ICurrentUser _currentUser;

    public RequestsController(IMarketplaceRepository repository, ICurrentUser currentUser)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateRequestApiRequest request, CancellationToken ct)
    {
        if (request == null)
        {
            return BadRequest(new { error = "BadRequest", message = "Request body is required." });
        }

        if (request.ProviderServiceId <= 0)
        {
            return BadRequest(new { error = "ValidationError", message = "ProviderServiceId must be greater than zero." });
        }

        if (string.IsNullOrWhiteSpace(request.Description))
        {
            return BadRequest(new { error = "ValidationError", message = "Description is required." });
        }

        if (request.Description.Trim().Length > 2000)
        {
            return BadRequest(new { error = "ValidationError", message = "Description cannot exceed 2000 characters." });
        }

        if (request.LocationLabel?.Trim().Length > 250)
        {
            return BadRequest(new { error = "ValidationError", message = "Location label cannot exceed 250 characters." });
        }

        if (request.AddressText?.Trim().Length > 500)
        {
            return BadRequest(new { error = "ValidationError", message = "Address text cannot exceed 500 characters." });
        }

        if (request.Latitude < -90 || request.Latitude > 90 || request.Longitude < -180 || request.Longitude > 180)
        {
            return BadRequest(new { error = "ValidationError", message = "Valid latitude and longitude coordinates are required." });
        }

        if (request.ScheduledStartUtc.HasValue && request.ScheduledStartUtc.Value < DateTime.UtcNow.AddMinutes(-5))
        {
            return BadRequest(new { error = "ValidationError", message = "ScheduledStartUtc cannot be in the past." });
        }

        if (request.ScheduledStartUtc.HasValue && request.ScheduledEndUtc.HasValue &&
            request.ScheduledEndUtc.Value <= request.ScheduledStartUtc.Value)
        {
            return BadRequest(new { error = "ValidationError", message = "ScheduledEndUtc must be strictly after ScheduledStartUtc." });
        }

        if ((request.BudgetMin.HasValue && (request.BudgetMin.Value < 0 || request.BudgetMin.Value > 10_000_000m)) ||
            (request.BudgetMax.HasValue && (request.BudgetMax.Value < 0 || request.BudgetMax.Value > 10_000_000m)))
        {
            return BadRequest(new { error = "ValidationError", message = "Budget values must be between 0 and 10,000,000." });
        }

        if (request.BudgetMin.HasValue && request.BudgetMax.HasValue &&
            request.BudgetMin.Value > request.BudgetMax.Value)
        {
            return BadRequest(new { error = "ValidationError", message = "BudgetMin cannot exceed BudgetMax." });
        }

        string locationSource = string.IsNullOrWhiteSpace(request.LocationSource)
            ? "GPS"
            : request.LocationSource.Trim();
        if (locationSource.Equals("GPS", StringComparison.OrdinalIgnoreCase))
            locationSource = "GPS";
        else if (locationSource.Equals("Area", StringComparison.OrdinalIgnoreCase))
            locationSource = "Area";
        else
            return BadRequest(new { error = "ValidationError", message = "LocationSource must be GPS or Area." });

        int customerUserId = _currentUser.RequireUserId();

        var command = new CreateRequestCommand(
            CustomerUserId: customerUserId,
            ProviderServiceId: request.ProviderServiceId,
            Description: request.Description.Trim(),
            LocationLabel: request.LocationLabel?.Trim(),
            AddressText: request.AddressText?.Trim(),
            Latitude: request.Latitude,
            Longitude: request.Longitude,
            LocationSource: locationSource,
            ScheduledStartUtc: request.ScheduledStartUtc,
            ScheduledEndUtc: request.ScheduledEndUtc,
            BudgetMin: request.BudgetMin,
            BudgetMax: request.BudgetMax
        );

        try
        {
            int requestId = await _repository.CreateRequestAsync(command, ct);
            return CreatedAtAction(nameof(GetDetails), new { id = requestId }, new
            {
                requestId,
                status = "Open",
                message = "Service request created successfully."
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = "ValidationError", message = ex.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (Exception)
        {
            return Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: "The service request could not be created.");
        }
    }

    [HttpGet("my-requests")]
    public async Task<IActionResult> GetMyRequests([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        int customerUserId = _currentUser.RequireUserId();
        var result = await _repository.GetCustomerRequestsAsync(customerUserId, page, pageSize, ct);
        return Ok(result);
    }

    [HttpGet("inbox")]
    [Authorize(Policy = AuthPolicies.Provider)]
    public async Task<IActionResult> GetInbox([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        int providerUserId = _currentUser.RequireUserId();
        var result = await _repository.GetProviderInboxAsync(providerUserId, page, pageSize, ct);
        return Ok(result);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetDetails(int id, CancellationToken ct)
    {
        int userId = _currentUser.RequireUserId();

        try
        {
            var details = await _repository.GetRequestDetailsAsync(id, userId, ct);
            if (details == null)
            {
                return NotFound(new { error = "NotFound", message = $"Request #{id} not found." });
            }

            return Ok(details);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
    }

    [HttpPost("{id:int}/cancel")]
    public async Task<IActionResult> Cancel(int id, CancellationToken ct)
    {
        int userId = _currentUser.RequireUserId();

        try
        {
            await _repository.CancelRequestAsync(id, userId, ct);
            return Ok(new { message = $"Request #{id} has been cancelled successfully." });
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
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = "InvalidOperation", message = ex.Message });
        }
    }
}

public record CreateRequestApiRequest(
    int ProviderServiceId,
    string Description,
    string? LocationLabel,
    string? AddressText,
    double Latitude,
    double Longitude,
    string? LocationSource,
    DateTime? ScheduledStartUtc,
    DateTime? ScheduledEndUtc,
    decimal? BudgetMin,
    decimal? BudgetMax
);

// Validates and manages customer service requests, provider inboxes, request details, and cancellations.
