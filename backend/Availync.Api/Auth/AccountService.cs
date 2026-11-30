using Availync.Identity;
using Availync.Api.Services;
using Availync.Data.Notifications;
using Microsoft.AspNetCore.Identity;

namespace Availync.Api.Auth;

public sealed class AccountService(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signInManager,
    IProviderIndexRefresher indexRefresher,
    INotificationRepository? notifications = null)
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

        await indexRefresher.RefreshProviderAsync(userId);

        if (notifications is not null)
        {
            await notifications.CreateAsync(new CreateNotificationCommand(
                RecipientUserId: userId,
                EventType: NotificationEventTypes.AccountSuspended,
                Title: "Account suspended",
                Description: "Your account has been suspended by an administrator.",
                RelatedEntityType: "User",
                RelatedEntityId: userId,
                IsEssential: true), cancellationToken);

            var adminIds = await notifications.GetAdminUserIdsAsync(cancellationToken);
            foreach (int adminId in adminIds)
            {
                await notifications.CreateAsync(new CreateNotificationCommand(
                    RecipientUserId: adminId,
                    EventType: NotificationEventTypes.AccountSuspended,
                    Title: $"User #{userId} suspended",
                    Description: $"Account #{userId} was deactivated by an administrator.",
                    RelatedEntityType: "User",
                    RelatedEntityId: userId,
                    IsEssential: true), cancellationToken);
            }
        }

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

        var stamp = await users.UpdateSecurityStampAsync(user);
        if (stamp.Succeeded)
        {
            await indexRefresher.RefreshProviderAsync(userId);

            if (notifications is not null)
            {
                await notifications.CreateAsync(new CreateNotificationCommand(
                    RecipientUserId: userId,
                    EventType: NotificationEventTypes.AccountReactivated,
                    Title: "Account reactivated",
                    Description: "Your account has been reactivated and is ready to use.",
                    RelatedEntityType: "User",
                    RelatedEntityId: userId,
                    IsEssential: true));
            }
        }
        return stamp;
    }
}
