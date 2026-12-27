using Availync.Data.Marketplace;
using Microsoft.Data.SqlClient;

namespace Availync.Data.Notifications;

public interface INotificationRepository
{
    Task<int?> CreateInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        CreateNotificationCommand command,
        CancellationToken ct = default);

    Task<int?> CreateAsync(
        CreateNotificationCommand command,
        CancellationToken ct = default);

    Task<IReadOnlyList<int>> GetAdminUserIdsAsync(
        SqlConnection connection,
        SqlTransaction? transaction = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<int>> GetAdminUserIdsAsync(CancellationToken ct = default);

    Task<PagedResult<NotificationDto>> GetNotificationsAsync(
        int userId,
        bool? unreadOnly = null,
        string? eventType = null,
        int page = 1,
        int pageSize = 20,
        string? role = null,
        CancellationToken ct = default);

    Task<int> GetUnreadCountAsync(int userId, string? role = null, CancellationToken ct = default);

    Task<bool> MarkAsReadAsync(int notificationId, int userId, CancellationToken ct = default);

    Task<int> MarkAllAsReadAsync(int userId, string? role = null, CancellationToken ct = default);

    Task<bool> DeleteAsync(int notificationId, int userId, CancellationToken ct = default);

    Task<int> DeleteAllAsync(int userId, string? role = null, CancellationToken ct = default);

    Task<NotificationPreferencesDto> GetPreferencesAsync(int userId, CancellationToken ct = default);

    Task<NotificationPreferencesDto> UpdatePreferencesAsync(
        int userId,
        UpdateNotificationPreferencesCommand command,
        CancellationToken ct = default);

    Task<IReadOnlyList<OutboxDispatchItem>> ClaimPendingOutboxBatchAsync(
        int batchSize = 50,
        CancellationToken ct = default);

    Task MarkOutboxDeliveredAsync(long outboxId, CancellationToken ct = default);

    Task MarkOutboxRetryOrFailedAsync(
        long outboxId,
        int currentRetryCount,
        int maxRetries,
        string error,
        CancellationToken ct = default);
}
