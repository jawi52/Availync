using System.Security.Claims;
using Availync.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Availync.Api.Hubs;

[Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
public sealed class NotificationHub : Hub
{
    public static string UserGroup(int userId) => $"user:{userId}";

    public override async Task OnConnectedAsync()
    {
        int userId = RequireUserId();
        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (TryGetUserId(out int userId))
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, UserGroup(userId));
        }

        await base.OnDisconnectedAsync(exception);
    }

    private int RequireUserId()
    {
        if (!TryGetUserId(out int userId))
        {
            throw new HubException("Authentication required.");
        }
        return userId;
    }

    private bool TryGetUserId(out int userId)
    {
        string? raw = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(raw, out userId) && userId > 0;
    }
}
