using System.Security.Claims;
using Availync.Data;
using Availync.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

namespace Availync.Api.Auth;

public sealed class VerifiedActiveUserHandler(
    UserManager<ApplicationUser> users)
    : AuthorizationHandler<VerifiedActiveUserRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        VerifiedActiveUserRequirement requirement)
    {
        string? id = context.User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (!int.TryParse(id, out int userId))
            return;

        var user = await users.FindByIdAsync(userId.ToString());

        if (user is { IsActive: true, EmailConfirmed: true })
            context.Succeed(requirement);
    }
}

public sealed class LiveAdminHandler(
    UserManager<ApplicationUser> users)
    : AuthorizationHandler<LiveAdminRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        LiveAdminRequirement requirement)
    {
        string? id = context.User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (!int.TryParse(id, out int userId))
            return;

        var user = await users.FindByIdAsync(userId.ToString());

        if (user is { IsActive: true, EmailConfirmed: true }
            && await users.IsInRoleAsync(user, "Admin")
            && await users.GetTwoFactorEnabledAsync(user)
            && context.User.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue))
        {
            context.Succeed(requirement);
        }
    }
}

public sealed class ActiveProviderHandler(
    IProviderProfileRepository profiles,
    UserManager<ApplicationUser> users)
    : AuthorizationHandler<ActiveProviderRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ActiveProviderRequirement requirement)
    {
        string? id = context.User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (!int.TryParse(id, out int userId))
            return;

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is { IsActive: true, EmailConfirmed: true } &&
            await profiles.IsActiveProviderAsync(userId))
            context.Succeed(requirement);
    }
}

public sealed class ProviderOnboardingHandler(
    IProviderProfileRepository profiles,
    UserManager<ApplicationUser> users)
    : AuthorizationHandler<ProviderOnboardingRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ProviderOnboardingRequirement requirement)
    {
        string? id = context.User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (!int.TryParse(id, out int userId))
            return;

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is { IsActive: true, EmailConfirmed: true } &&
            await profiles.HasNonSuspendedProviderProfileAsync(userId))
            context.Succeed(requirement);
    }
}
