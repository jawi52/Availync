using Availync.Api.Auth;
using Availync.Api.Controllers;
using Availync.Api.Hubs;
using Availync.Api.Services;
using Availync.Data.Marketplace;
using Availync.Data.Messaging;
using Availync.Data.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.NotificationsAndMessaging;

public class NotificationsAndMessagingSecurityAndUnitTests
{
    [Fact]
    public void HubsAndControllers_RequireVerifiedActiveUserPolicy()
    {
        Assert.Equal(AuthPolicies.VerifiedActiveUser,
            typeof(NotificationHub).GetCustomAttributes(typeof(AuthorizeAttribute), true)
                .Cast<AuthorizeAttribute>().Single().Policy);

        Assert.Equal(AuthPolicies.VerifiedActiveUser,
            typeof(ChatHub).GetCustomAttributes(typeof(AuthorizeAttribute), true)
                .Cast<AuthorizeAttribute>().Single().Policy);

        Assert.Equal(AuthPolicies.VerifiedActiveUser,
            typeof(NotificationsController).GetCustomAttributes(typeof(AuthorizeAttribute), true)
                .Cast<AuthorizeAttribute>().Single().Policy);

        Assert.Equal(AuthPolicies.VerifiedActiveUser,
            typeof(ConversationsController).GetCustomAttributes(typeof(AuthorizeAttribute), true)
                .Cast<AuthorizeAttribute>().Single().Policy);
    }

    [Fact]
    public void SlidingWindowMessageRateLimiter_EnforcesPerUserBurstLimit()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Messaging:RateLimitMaxMessages"] = "3",
                ["Messaging:RateLimitWindowSeconds"] = "30"
            })
            .Build();

        var limiter = new SlidingWindowMessageRateLimiter(config);

        Assert.True(limiter.TryAcquire(101));
        Assert.True(limiter.TryAcquire(101));
        Assert.True(limiter.TryAcquire(101));
        Assert.False(limiter.TryAcquire(101));

        // Separate user is unaffected
        Assert.True(limiter.TryAcquire(202));
    }

    [Fact]
    public async Task ConversationsController_Returns410Gone_WhenConversationIsCleared()
    {
        var controller = new ConversationsController(
            new ClearedStubMessagingRepository(),
            new StubCurrentUser(55),
            new SlidingWindowMessageRateLimiter(new ConfigurationBuilder().Build()),
            new NoOpHubContext<ChatHub>());

        var getResult = await controller.GetMessages(10);
        var getStatus = Assert.IsType<ObjectResult>(getResult);
        Assert.Equal(410, getStatus.StatusCode);

        var postResult = await controller.SendMessage(10, new SendMessageApiRequest("Hello"));
        var postStatus = Assert.IsType<ObjectResult>(postResult);
        Assert.Equal(410, postStatus.StatusCode);
    }

    [Fact]
    public async Task NotificationsController_Returns404_WhenMarkingOrDeletingAnotherUsersNotification()
    {
        var controller = new NotificationsController(
            new OwnershipRejectingNotificationRepo(),
            new StubCurrentUser(55));

        Assert.IsType<NotFoundObjectResult>(await controller.MarkAsRead(999));
        Assert.IsType<NotFoundObjectResult>(await controller.Delete(999));
    }

    private sealed class StubCurrentUser(int userId) : ICurrentUser
    {
        public int? UserId => userId;
        public string? Email => "test@availync.local";
        public bool IsAuthenticated => true;
        public IEnumerable<string> Roles => Array.Empty<string>();
        public int RequireUserId() => userId;
    }

    private sealed class ClearedStubMessagingRepository : IMessagingRepository
    {
        public Task<int> EnsureConversationInTransactionAsync(Microsoft.Data.SqlClient.SqlConnection c, Microsoft.Data.SqlClient.SqlTransaction t, int r, int cu, int pu, CancellationToken ct = default) => Task.FromResult(1);
        public Task LinkConversationToJobInTransactionAsync(Microsoft.Data.SqlClient.SqlConnection c, Microsoft.Data.SqlClient.SqlTransaction t, int r, int j, int cu, int pu, CancellationToken ct = default) => Task.CompletedTask;
        public Task<ClearedConversationInfo?> ClearConversationForCompletedJobInTransactionAsync(Microsoft.Data.SqlClient.SqlConnection c, Microsoft.Data.SqlClient.SqlTransaction t, int j, int r, CancellationToken ct = default) => Task.FromResult<ClearedConversationInfo?>(null);
        public Task<PagedResult<ConversationDto>> GetConversationsAsync(int userId, int page = 1, int pageSize = 20, string? role = null, CancellationToken ct = default) => Task.FromResult(new PagedResult<ConversationDto>(Array.Empty<ConversationDto>(), 0, 1, 20));
        public Task<ConversationDto?> GetConversationByIdAsync(int conversationId, int userId, CancellationToken ct = default) => Task.FromResult<ConversationDto?>(null);
        public Task<PagedResult<MessageDto>> GetMessagesAsync(int conversationId, int userId, int page = 1, int pageSize = 50, CancellationToken ct = default) => throw new ConversationClearedException("Cleared");
        public Task<SendMessageResult> SendMessageAsync(int conversationId, int senderUserId, string content, CancellationToken ct = default) => throw new ConversationClearedException("Cleared");
        public Task<MarkReadResult> MarkConversationReadAsync(int conversationId, int userId, CancellationToken ct = default) => throw new ConversationClearedException("Cleared");
        public Task<int> GetTotalUnreadMessageCountAsync(int userId, string? role = null, CancellationToken ct = default) => Task.FromResult(0);
        public Task<bool> IsParticipantAsync(int conversationId, int userId, CancellationToken ct = default) => Task.FromResult(true);
        public Task<ConversationReportResult> ReportConversationAsync(int conversationId, int reportingUserId, string reason, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class OwnershipRejectingNotificationRepo : INotificationRepository
    {
        public Task<int?> CreateInTransactionAsync(Microsoft.Data.SqlClient.SqlConnection c, Microsoft.Data.SqlClient.SqlTransaction t, CreateNotificationCommand cmd, CancellationToken ct = default) => Task.FromResult<int?>(null);
        public Task<int?> CreateAsync(CreateNotificationCommand cmd, CancellationToken ct = default) => Task.FromResult<int?>(null);
        public Task<IReadOnlyList<int>> GetAdminUserIdsAsync(Microsoft.Data.SqlClient.SqlConnection c, Microsoft.Data.SqlClient.SqlTransaction? t = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<int>>(Array.Empty<int>());
        public Task<IReadOnlyList<int>> GetAdminUserIdsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<int>>(Array.Empty<int>());
        public Task<PagedResult<NotificationDto>> GetNotificationsAsync(int userId, bool? unreadOnly = null, string? eventType = null, int page = 1, int pageSize = 20, string? role = null, CancellationToken ct = default) => Task.FromResult(new PagedResult<NotificationDto>(Array.Empty<NotificationDto>(), 0, 1, 20));
        public Task<int> GetUnreadCountAsync(int userId, string? role = null, CancellationToken ct = default) => Task.FromResult(0);
        public Task<bool> MarkAsReadAsync(int notificationId, int userId, CancellationToken ct = default) => Task.FromResult(false);
        public Task<int> MarkAllAsReadAsync(int userId, string? role = null, CancellationToken ct = default) => Task.FromResult(0);
        public Task<bool> DeleteAsync(int notificationId, int userId, CancellationToken ct = default) => Task.FromResult(false);
        public Task<int> DeleteAllAsync(int userId, string? role = null, CancellationToken ct = default) => Task.FromResult(0);
        public Task<NotificationPreferencesDto> GetPreferencesAsync(int userId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<NotificationPreferencesDto> UpdatePreferencesAsync(int userId, UpdateNotificationPreferencesCommand command, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<OutboxDispatchItem>> ClaimPendingOutboxBatchAsync(int batchSize = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<OutboxDispatchItem>>(Array.Empty<OutboxDispatchItem>());
        public Task MarkOutboxDeliveredAsync(long outboxId, CancellationToken ct = default) => Task.CompletedTask;
        public Task MarkOutboxRetryOrFailedAsync(long outboxId, int currentRetryCount, int maxRetries, string error, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NoOpHubContext<THub> : IHubContext<THub> where THub : Hub
    {
        public IHubClients Clients => throw new NotImplementedException();
        public IGroupManager Groups => throw new NotImplementedException();
    }
}
