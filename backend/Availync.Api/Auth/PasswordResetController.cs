using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Auth;

[ApiController]
[Route("api/auth")]
[AllowAnonymous]
public sealed class PasswordResetController : ControllerBase
{
    [HttpPost("forgot-password"), HttpPost("reset-password")]
    public IActionResult EmailPasswordRecoveryDisabled() => StatusCode(StatusCodes.Status410Gone,
        new { message = "Email-based password recovery is disabled. Sign in with Google." });
}
