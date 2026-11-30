using Availync.Identity;
using Availync.Api.Services;
using Microsoft.AspNetCore.Identity;

namespace Availync.Api.Auth;

public sealed class AccountService(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signInManager,
    IProviderIndexRefresher indexRefresher)
{
    public async Task<IdentityResult> DeactivateAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString());

        if (user is null)
        {
            return IdentityResult.Failed(
                new IdentityError
                {
                    Description = "Account operation failed."
                });
        }

        user.IsActive = false;

        var update = await users.UpdateAsync(user);

        if (!update.Succeeded)
            return update;

        var stamp = await users.UpdateSecurityStampAsync(user);

        if (!stamp.Succeeded)
            return stamp;

        // Remove the provider immediately from the in-memory discovery snapshot.
        await indexRefresher.RefreshProviderAsync(userId);

        // SignInManager can clear only the current response's cookie.
        // Other devices are invalidated by the updated security stamp.
        var currentId = signInManager.Context.User
            .FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        if (int.TryParse(currentId, out int currentUserId) &&
            currentUserId == userId)
        {
            await signInManager.SignOutAsync();
        }

        return IdentityResult.Success;
    }

    public async Task<IdentityResult> ReactivateAsync(int userId)
    {
        var user = await users.FindByIdAsync(userId.ToString());

        if (user is null)
        {
            return IdentityResult.Failed(
                new IdentityError
                {
                    Description = "Account operation failed."
                });
        }

        user.IsActive = true;

        var update = await users.UpdateAsync(user);

        if (!update.Succeeded)
            return update;

        // A fresh stamp keeps cookies issued before deactivation invalid.
        var stamp = await users.UpdateSecurityStampAsync(user);
        if (stamp.Succeeded)
            await indexRefresher.RefreshProviderAsync(userId);
        return stamp;
    }
}