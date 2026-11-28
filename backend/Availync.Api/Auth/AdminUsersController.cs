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
    UserManager<ApplicationUser> users) : ControllerBase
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
