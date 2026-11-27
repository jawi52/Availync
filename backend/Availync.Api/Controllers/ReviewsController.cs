using Availync.Api.Auth;
using Availync.Api.Services;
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

    public ReviewsController(
        IReviewsRepository reviews,
        ICurrentUser currentUser,
        IProviderIndexRefresher providerIndexRefresher)
    {
        _reviews = reviews;
        _currentUser = currentUser;
        _providerIndexRefresher = providerIndexRefresher;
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

        return Ok(result);
    }
}