using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Auth;

[ApiController]
[Route("api/admin/users")]
[Authorize(Policy = AuthPolicies.Admin)]
public sealed class AdminUsersController(AccountService accounts) : ControllerBase
{
    [HttpPost("{id:int}/deactivate")]
    public async Task<IActionResult> Deactivate(int id)
    {
        var result = await accounts.DeactivateAsync(
            id,
            HttpContext.RequestAborted);

        return result.Succeeded
            ? NoContent()
            : Problem(
                statusCode: 404,
                title: "The account operation could not be completed.");
    }

    [HttpPost("{id:int}/reactivate")]
    public async Task<IActionResult> Reactivate(int id)
    {
        var result = await accounts.ReactivateAsync(id);

        return result.Succeeded
            ? NoContent()
            : Problem(
                statusCode: 404,
                title: "The account operation could not be completed.");
    }
}