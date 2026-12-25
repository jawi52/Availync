using Availync.Api.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Availync.Api.Auth;

[ApiController]
[Route("api/auth")]
[AllowAnonymous]
[EnableRateLimiting(PasswordResetExtensions.PasswordResetRateLimitPolicy)]
public sealed class PasswordResetController(
    PasswordResetService resetService) : ControllerBase
{
    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword(
        [FromBody] ForgotPasswordRequest? request,
        CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Email) || request.Email.Trim().Length > 256)
            return BadRequest(new { error = "A valid email address is required." });

        var origin = Request is not null && Request.Host.HasValue
            ? $"{Request.Scheme}://{Request.Host}"
            : null;

        await resetService.SendResetLinkIfEligibleAsync(
            request.Email,
            cancellationToken,
            origin);

        return Accepted(new
        {
            message = "If an eligible account exists, a password-reset code and link have been sent."
        });
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(
        [FromBody] ResetPasswordRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null ||
            request.UserId <= 0 ||
            string.IsNullOrWhiteSpace(request.Token) ||
            string.IsNullOrEmpty(request.NewPassword) ||
            request.NewPassword.Length < 10)
        {
            return BadRequest(new { error = "Invalid password reset request. Passwords must be at least 10 characters." });
        }

        if (request.NewPassword != request.ConfirmPassword)
            return BadRequest(new { error = "Passwords do not match." });

        var outcome = await resetService.ResetAsync(request, cancellationToken);
        return outcome switch
        {
            PasswordResetOutcome.Succeeded => Ok(new { message = "Password has been reset successfully." }),
            PasswordResetOutcome.InvalidRequest => BadRequest(new { error = "Invalid or expired password reset token." }),
            _ => StatusCode(StatusCodes.Status500InternalServerError, new { error = "Password reset could not be completed." })
        };
    }

    [HttpPost("password-reset/otp")]
    public async Task<IActionResult> ResetPasswordWithOtp(
        [FromBody] ResetPasswordWithOtpRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null ||
            string.IsNullOrWhiteSpace(request.Email) ||
            string.IsNullOrWhiteSpace(request.Code) ||
            string.IsNullOrEmpty(request.NewPassword) ||
            request.NewPassword.Length < 10)
        {
            return BadRequest(new { error = "Email, 6-digit verification code, and a 10+ character password are required." });
        }

        if (request.NewPassword != request.ConfirmPassword)
            return BadRequest(new { error = "Passwords do not match." });

        var outcome = await resetService.ResetWithOtpAsync(request, cancellationToken);
        return outcome switch
        {
            PasswordResetOutcome.Succeeded => Ok(new { message = "Password has been reset successfully." }),
            PasswordResetOutcome.InvalidRequest => BadRequest(new { error = "Invalid or expired verification code." }),
            _ => StatusCode(StatusCodes.Status500InternalServerError, new { error = "Password reset could not be completed." })
        };
    }
}
