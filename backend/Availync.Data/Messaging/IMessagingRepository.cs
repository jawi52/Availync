using Availync.Data.Marketplace;
using Microsoft.Data.SqlClient;

namespace Availync.Data.Messaging;

public interface IMessagingRepository
{
    Task<int> EnsureConversationInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        int requestId,
        int customerUserId,
        int providerUserId,
        CancellationToken ct = default);

    Task LinkConversationToJobInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        int requestId,
        int jobId,
        int customerUserId,
        int providerUserId,
        CancellationToken ct = default);

    Task<ClearedConversationInfo?> ClearConversationForCompletedJobInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        int jobId,
        int requestId,
        CancellationToken ct = default);

    Task<PagedResult<ConversationDto>> GetConversationsAsync(
        int userId,
        int page = 1,
        int pageSize = 20,
        string? role = null,
        CancellationToken ct = default);

    Task<ConversationDto?> GetConversationByIdAsync(
        int conversationId,
        int userId,
        CancellationToken ct = default);

    Task<PagedResult<MessageDto>> GetMessagesAsync(
        int conversationId,
        int userId,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default);

    Task<SendMessageResult> SendMessageAsync(
        int conversationId,
        int senderUserId,
        string content,
        CancellationToken ct = default);

    Task<MarkReadResult> MarkConversationReadAsync(
        int conversationId,
        int userId,
        CancellationToken ct = default);

    Task<int> GetTotalUnreadMessageCountAsync(int userId, string? role = null, CancellationToken ct = default);

    Task<bool> IsParticipantAsync(int conversationId, int userId, CancellationToken ct = default);

    Task<ConversationReportResult> ReportConversationAsync(
        int conversationId,
        int reportingUserId,
        string reason,
        CancellationToken ct = default);
}
