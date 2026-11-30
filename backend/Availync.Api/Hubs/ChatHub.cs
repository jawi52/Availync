using System.Security.Claims;
using Availync.Api.Auth;
using Availync.Api.Services;
using Availync.Data.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Availync.Api.Hubs;

[Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
public sealed class ChatHub : Hub
{
    private readonly IMessagingRepository _messaging;
    private readonly IMessageRateLimiter _rateLimiter;

    public ChatHub(IMessagingRepository messaging, IMessageRateLimiter rateLimiter)
    {
        _messaging = messaging;
        _rateLimiter = rateLimiter;
    }

    public static string UserGroup(int userId) => $"user:{userId}";
    public static string ConversationGroup(int conversationId) => $"conv:{conversationId}";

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

    public async Task JoinConversation(int conversationId)
    {
        int userId = RequireUserId();

        try
        {
            var conv = await _messaging.GetConversationByIdAsync(conversationId, userId, Context.ConnectionAborted);
            if (conv == null)
            {
                throw new HubException("Conversation not found.");
            }

            if (string.Equals(conv.Status, "Cleared", StringComparison.OrdinalIgnoreCase))
            {
                throw new HubException("This conversation was cleared after job completion.");
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, ConversationGroup(conversationId));
        }
        catch (UnauthorizedAccessException)
        {
            throw new HubException("You are not authorized to join this conversation.");
        }
    }

    public async Task LeaveConversation(int conversationId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, ConversationGroup(conversationId));
    }

    public async Task SendMessage(int conversationId, string content)
    {
        int senderUserId = RequireUserId();

        if (!_rateLimiter.TryAcquire(senderUserId))
        {
            throw new HubException("Too many messages sent. Please wait a moment.");
        }

        try
        {
            var result = await _messaging.SendMessageAsync(
                conversationId,
                senderUserId,
                content,
                Context.ConnectionAborted);

            await Clients.Group(UserGroup(senderUserId))
                .SendAsync("MessageReceived", result.Message, Context.ConnectionAborted);

            await Clients.Group(UserGroup(result.RecipientUserId))
                .SendAsync("MessageReceived", result.Message, Context.ConnectionAborted);
        }
        catch (ConversationClearedException ex)
        {
            throw new HubException(ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new HubException(ex.Message);
        }
        catch (ArgumentException ex)
        {
            throw new HubException(ex.Message);
        }
        catch (ConversationNotFoundException ex)
        {
            throw new HubException(ex.Message);
        }
    }

    public async Task MarkAsRead(int conversationId)
    {
        int userId = RequireUserId();

        try
        {
            var result = await _messaging.MarkConversationReadAsync(conversationId, userId, Context.ConnectionAborted);

            var payload = new
            {
                result.ConversationId,
                readByUserId = userId,
                result.LastReadMessageId,
                result.ReadAtUtc
            };

            await Clients.Group(UserGroup(result.OtherParticipantUserId))
                .SendAsync("MessagesRead", payload, Context.ConnectionAborted);
            await Clients.Group(UserGroup(userId))
                .SendAsync("MessagesRead", payload, Context.ConnectionAborted);
        }
        catch (ConversationClearedException ex)
        {
            throw new HubException(ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new HubException(ex.Message);
        }
        catch (ConversationNotFoundException ex)
        {
            throw new HubException(ex.Message);
        }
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
