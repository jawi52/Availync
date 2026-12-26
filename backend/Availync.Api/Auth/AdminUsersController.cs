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
    IAdminAuditService? auditService = null,
    AvailyncIdentityDbContext? identityDb = null) : ControllerBase
{
    private static readonly SemaphoreSlim AdminMutationLock = new(1, 1);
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

        Dictionary<int, IList<string>> rolesByUserId;
        if (identityDb is not null && pageUsers.Count > 0)
        {
            var userIds = pageUsers.Select(u => u.Id).ToList();
            var roleRows = await (
                from ur in identityDb.UserRoles.AsNoTracking()
                join r in identityDb.Roles.AsNoTracking() on ur.RoleId equals r.Id
                where userIds.Contains(ur.UserId) && r.Name != null
                select new { ur.UserId, RoleName = r.Name! }
            ).ToListAsync(cancellationToken);

            rolesByUserId = roleRows
                .GroupBy(row => row.UserId)
                .ToDictionary(g => g.Key, g => (IList<string>)g.Select(x => x.RoleName).ToList());
        }
        else
        {
            rolesByUserId = new Dictionary<int, IList<string>>(pageUsers.Count);
            foreach (var user in pageUsers)
                rolesByUserId[user.Id] = await users.GetRolesAsync(user);
        }

        var items = pageUsers
            .Select(user => new AdminUserListItem(
                user.Id,
                user.DisplayName,
                user.Email,
                rolesByUserId.TryGetValue(user.Id, out var r) ? r : Array.Empty<string>(),
                user.IsActive,
                user.EmailConfirmed,
                user.CreatedAtUtc))
            .ToList();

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

        await AdminMutationLock.WaitAsync(HttpContext.RequestAborted);
        try
        {
            var target = await users.FindByIdAsync(id.ToString());
            if (target is not null && target.IsActive && target.EmailConfirmed &&
                await users.IsInRoleAsync(target, "Admin") &&
                await CountOtherActiveConfirmedAdminsAsync(id, HttpContext.RequestAborted) == 0)
            {
                return Conflict(new { error = "Cannot deactivate the last active confirmed administrator account." });
            }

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
        finally
        {
            AdminMutationLock.Release();
        }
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

        await AdminMutationLock.WaitAsync(ct);
        try
        {
            var target = await users.FindByIdAsync(id.ToString());
            if (target is null)
                return NotFound(new { error = "User not found." });

            if (role == "Admin" && request.Assign && (!target.IsActive || !target.EmailConfirmed))
                return BadRequest(new { error = "Only active, email-confirmed accounts may be granted the Admin role." });

            if (role == "Admin" && !request.Assign && target.IsActive && target.EmailConfirmed &&
                await users.IsInRoleAsync(target, "Admin") &&
                await CountOtherActiveConfirmedAdminsAsync(id, ct) == 0)
            {
                return Conflict(new { error = "Cannot revoke the Admin role from the last active confirmed administrator." });
            }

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
        finally
        {
            AdminMutationLock.Release();
        }
    }

    private async Task<int> CountOtherActiveConfirmedAdminsAsync(int excludedUserId, CancellationToken ct)
    {
        if (identityDb is not null)
        {
            return await (
                from ur in identityDb.UserRoles.AsNoTracking()
                join r in identityDb.Roles.AsNoTracking() on ur.RoleId equals r.Id
                join u in identityDb.Users.AsNoTracking() on ur.UserId equals u.Id
                where r.Name == "Admin" && u.IsActive && u.EmailConfirmed && u.Id != excludedUserId
                select u.Id
            ).Distinct().CountAsync(ct);
        }

        var admins = await users.GetUsersInRoleAsync("Admin");
        return admins.Count(u => u.IsActive && u.EmailConfirmed && u.Id != excludedUserId);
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

// Provides audited admin user listing with batched role loading, activation controls, and last-admin protection.
