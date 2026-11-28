using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Availync.Api.Extensions;
namespace Availync.Api.Auth;

[ApiController]
[Route("api/auth")]
[AllowAnonymous]
[EnableRateLimiting(PasswordResetExtensions.PasswordResetRateLimitPolicy)]
public sealed class PasswordResetController(
    PasswordResetService passwordResetService) : ControllerBase
{
    private const string GenericMessage =
        "If an eligible account exists, password-reset instructions will be sent.";

    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            await passwordResetService.SendResetLinkIfEligibleAsync(
                request.Email,
                cancellationToken);
        }

        // Same status and body for unknown, unconfirmed, inactive and eligible accounts.
        return Accepted(new { message = GenericMessage });
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(
        ResetPasswordRequest request)
    {
        var result = await passwordResetService.ResetAsync(request);

        if (result == PasswordResetOutcome.InvalidRequest)
        {
            return BadRequest(new
            {
                message = "The reset request is invalid or has expired."
            });
        }

        if (result == PasswordResetOutcome.SecurityStampUpdateFailed)
        {
            return Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "The password was changed, but existing sessions could not be invalidated.");
        }

        return Ok(new { message = "Password reset successfully." });
    }
}
