namespace Availync.Data.Messaging;

public sealed class ConversationNotFoundException : Exception
{
    public ConversationNotFoundException(string message) : base(message) { }
}

public sealed class ConversationClearedException : InvalidOperationException
{
    public ConversationClearedException(string message) : base(message) { }
}

public sealed record ConversationDto(
    int ConversationId,
    int RequestId,
    int? JobId,
    int CustomerUserId,
    string CustomerName,
    int ProviderUserId,
    string ProviderName,
    string ServiceTitle,
    string CategoryName,
    string RequestStatus,
    string? JobStatus,
    string Status,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? ClearedAtUtc,
    string? ClearedReason,
    string? LastMessagePreview,
    DateTime? LastMessageAtUtc,
    int UnreadCount);

public sealed record MessageDto(
    long MessageId,
    int ConversationId,
    int SenderUserId,
    string SenderName,
    string MessageContent,
    DateTime CreatedAtUtc,
    DateTime? DeliveredAtUtc,
    DateTime? ReadAtUtc);

public sealed record SendMessageResult(
    MessageDto Message,
    int RecipientUserId,
    int? NotificationId);

public sealed record MarkReadResult(
    int ConversationId,
    int UpdatedCount,
    long? LastReadMessageId,
    DateTime ReadAtUtc,
    int OtherParticipantUserId);

public sealed record ClearedConversationInfo(
    int ConversationId,
    int JobId,
    int RequestId,
    int CustomerUserId,
    int ProviderUserId,
    DateTime ClearedAtUtc);

public sealed record ConversationReportResult(
    int ReportId,
    int ConversationId,
    IReadOnlyList<int> AdminUserIds);
