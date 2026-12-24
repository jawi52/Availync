using Availync.Api.Auth;
using Availync.Api.Services;
using Availync.Data.Notifications;
using Availync.Data.Reviews;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Marketplace.Controllers;

[ApiController]
[Route("api")]
public sealed class ReviewsController : ControllerBase
{
    private readonly IReviewsRepository _reviews;
    private readonly ICurrentUser _currentUser;
    private readonly IProviderIndexRefresher _providerIndexRefresher;
    private readonly INotificationRepository? _notifications;
    private readonly IAdminAuditService? _auditService;

    public ReviewsController(
        IReviewsRepository reviews,
        ICurrentUser currentUser,
        IProviderIndexRefresher providerIndexRefresher,
        INotificationRepository? notifications = null,
        IAdminAuditService? auditService = null)
    {
        _reviews = reviews;
        _currentUser = currentUser;
        _providerIndexRefresher = providerIndexRefresher;
        _notifications = notifications;
        _auditService = auditService;
    }

    public sealed record SubmitReviewRequest(
        int Rating,
        string? Comment);

    public sealed record SetReviewVisibilityRequest(
        bool Visible);

    [HttpPost("jobs/{jobId:int}/review")]
    [Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
    public async Task<IActionResult> SubmitReview(
        int jobId,
        [FromBody] SubmitReviewRequest request,
        CancellationToken ct)
    {
        if (request.Rating is < 1 or > 5)
        {
            return BadRequest(new
            {
                message = "Rating must be between 1 and 5."
            });
        }

        if (request.Comment?.Length > 2000)
        {
            return BadRequest(new
            {
                message = "Comment cannot exceed 2000 characters."
            });
        }

        try
        {
            var result = await _reviews.CreateAsync(
                new CreateReviewCommand(
                    jobId,
                    _currentUser.RequireUserId(),
                    request.Rating,
                    request.Comment),
                ct);

            await _providerIndexRefresher.RefreshProviderAsync(
                result.ProviderUserId);

            if (_notifications != null)
            {
                await _notifications.CreateAsync(new CreateNotificationCommand(
                    RecipientUserId: result.ProviderUserId,
                    EventType: NotificationEventTypes.ReviewReceived,
                    Title: $"New {request.Rating}-star review received",
                    Description: $"A customer submitted a {request.Rating}-star review for Job #{jobId}.",
                    RelatedEntityType: "Review",
                    RelatedEntityId: result.ReviewId,
                    DedupeKey: $"review-received:{result.ReviewId}"), ct);
            }

            return Created(
                $"/api/providers/{result.ProviderUserId}/reviews",
                new
                {
                    reviewId = result.ReviewId,
                    providerUserId = result.ProviderUserId
                });
        }
        catch (ReviewNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (ReviewRuleException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ReviewAlreadyExistsException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpGet("providers/{providerUserId:int}/reviews")]
    [AllowAnonymous]
    public async Task<IActionResult> GetProviderReviews(
        int providerUserId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _reviews.GetProviderReviewsAsync(
            providerUserId,
            page,
            pageSize,
            ct);

        return Ok(result);
    }

    [HttpGet("admin/reviews")]
    [Authorize(Policy = AuthPolicies.Admin)]
    public async Task<IActionResult> GetAdminReviews(
        [FromQuery] string? visibility = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        if (visibility is not null &&
            !visibility.Equals("Visible", StringComparison.OrdinalIgnoreCase) &&
            !visibility.Equals("Hidden", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new
            {
                message = "Visibility must be either 'Visible' or 'Hidden'."
            });
        }

        if (search?.Length > 100)
        {
            return BadRequest(new
            {
                message = "Search cannot exceed 100 characters."
            });
        }

        var result = await _reviews.GetAdminReviewsAsync(
            visibility is null
                ? null
                : char.ToUpperInvariant(visibility[0]) +
                  visibility[1..].ToLowerInvariant(),
            search,
            page,
            pageSize,
            ct);

        return Ok(result);
    }

    [HttpPatch("admin/reviews/{reviewId:int}/visibility")]
    [Authorize(Policy = AuthPolicies.Admin)]
    public async Task<IActionResult> SetVisibility(
        int reviewId,
        [FromBody] SetReviewVisibilityRequest request,
        CancellationToken ct)
    {
        var result = await _reviews.SetVisibilityAsync(
            reviewId,
            request.Visible,
            ct);

        if (result is null)
        {
            return NotFound(new
            {
                message = $"Review #{reviewId} was not found."
            });
        }

        await _providerIndexRefresher.RefreshProviderAsync(
            result.ProviderUserId);

        if (_notifications != null)
        {
            await _notifications.CreateAsync(new CreateNotificationCommand(
                RecipientUserId: result.ProviderUserId,
                EventType: NotificationEventTypes.ReviewModerated,
                Title: request.Visible ? "Review restored" : "Review hidden by moderation",
                Description: $"Review #{reviewId} visibility was set to {(request.Visible ? "Visible" : "Hidden")}.",
                RelatedEntityType: "Review",
                RelatedEntityId: reviewId,
                IsEssential: true), ct);
        }

        if (_auditService is not null)
        {
            await _auditService.LogAsync(
                _currentUser.RequireUserId(),
                request.Visible ? "ReviewRestored" : "ReviewHidden",
                "Review",
                reviewId,
                $"Set review #{reviewId} visibility to {(request.Visible ? "Visible" : "Hidden")}.",
                ct);
        }

        return Ok(result);
    }
}
