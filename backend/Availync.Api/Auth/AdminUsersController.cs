using Availync.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Availync.Api.Auth;

[ApiController]
[Route("api/admin/users")]
[Authorize(Policy = AuthPolicies.Admin)]
public sealed class AdminUsersController(
    AccountService accounts,
    UserManager<ApplicationUser> users,
    ICurrentUser currentUser,
    IAdminAuditService? auditService = null) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetUsers(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] bool? emailConfirmed = null,
        CancellationToken cancellationToken = default)
    {
        if (search?.Length > 100)
        {
            return BadRequest(new
            {
                message = "Search cannot exceed 100 characters."
            });
        }

        page = Math.Clamp(page, 1, 1_000_000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();

        IQueryable<ApplicationUser> query = users.Users.AsNoTracking();

        if (search is not null)
        {
            query = query.Where(user =>
                user.DisplayName.Contains(search) ||
                (user.Email != null && user.Email.Contains(search)));
        }

        if (isActive.HasValue)
            query = query.Where(user => user.IsActive == isActive.Value);

        if (emailConfirmed.HasValue)
        {
            query = query.Where(user =>
                user.EmailConfirmed == emailConfirmed.Value);
        }

        int totalCount = await query.CountAsync(cancellationToken);

        var pageUsers = await query
            .OrderByDescending(user => user.CreatedAtUtc)
            .ThenByDescending(user => user.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = new List<AdminUserListItem>(pageUsers.Count);

        foreach (var user in pageUsers)
        {
            var roles = await users.GetRolesAsync(user);

            items.Add(new AdminUserListItem(
                user.Id,
                user.DisplayName,
                user.Email,
                roles,
                user.IsActive,
                user.EmailConfirmed,
                user.CreatedAtUtc));
        }

        return Ok(new PagedAdminUsersResult(
            items,
            totalCount,
            page,
            pageSize));
    }

    [HttpPost("{id:int}/deactivate")]
    public async Task<IActionResult> Deactivate(int id)
    {
        int actorId = currentUser.RequireUserId();
        if (actorId == id)
            return BadRequest(new { error = "You cannot deactivate your own administrator account." });

        var result = await accounts.DeactivateAsync(
            id,
            HttpContext.RequestAborted);

        if (result.Succeeded && auditService is not null)
        {
            await auditService.LogAsync(actorId, "UserDeactivated", "User", id,
                $"Deactivated user account #{id}.", HttpContext.RequestAborted);
        }

        return result.Succeeded
            ? NoContent()
            : Problem(
                statusCode: 404,
                title: "The account operation could not be completed.");
    }

    [HttpPost("{id:int}/reactivate")]
    public async Task<IActionResult> Reactivate(int id)
    {
        int actorId = currentUser.RequireUserId();
        var result = await accounts.ReactivateAsync(id);

        if (result.Succeeded && auditService is not null)
        {
            await auditService.LogAsync(actorId, "UserReactivated", "User", id,
                $"Reactivated user account #{id}.", HttpContext.RequestAborted);
        }

        return result.Succeeded
            ? NoContent()
            : Problem(
                statusCode: 404,
                title: "The account operation could not be completed.");
    }

    [HttpPost("{id:int}/roles")]
    public async Task<IActionResult> UpdateRole(
        int id,
        [FromBody] UpdateUserRoleRequest? request,
        CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Role))
            return BadRequest(new { error = "Role is required." });

        var allowedRoles = new[] { "Customer", "Provider", "Admin" };
        var role = allowedRoles.FirstOrDefault(r => r.Equals(request.Role.Trim(), StringComparison.OrdinalIgnoreCase));
        if (role is null)
            return BadRequest(new { error = "Role must be Customer, Provider, or Admin." });

        int actorId = currentUser.RequireUserId();
        if (actorId == id && role == "Admin" && !request.Assign)
            return BadRequest(new { error = "You cannot remove your own Admin role." });

        var target = await users.FindByIdAsync(id.ToString());
        if (target is null)
            return NotFound(new { error = "User not found." });

        IdentityResult result = request.Assign
            ? await users.AddToRoleAsync(target, role)
            : await users.RemoveFromRoleAsync(target, role);

        if (!result.Succeeded)
            return BadRequest(new { error = string.Join(" ", result.Errors.Select(e => e.Description)) });

        await users.UpdateSecurityStampAsync(target);
        if (auditService is not null)
        {
            await auditService.LogAsync(actorId, request.Assign ? "RoleAssigned" : "RoleRevoked", "User", id,
                $"{(request.Assign ? "Assigned" : "Revoked")} role '{role}' on user #{id}.", ct);
        }

        var updatedRoles = await users.GetRolesAsync(target);
        return Ok(new { id = target.Id, roles = updatedRoles });
    }
}

public sealed record UpdateUserRoleRequest(string Role, bool Assign);

public sealed record AdminUserListItem(
    int Id,
    string DisplayName,
    string? Email,
    IList<string> Roles,
    bool IsActive,
    bool EmailConfirmed,
    DateTime CreatedAtUtc);

public sealed record PagedAdminUsersResult(
    IReadOnlyList<AdminUserListItem> Items,
    int TotalCount,
    int Page,
    int PageSize);
