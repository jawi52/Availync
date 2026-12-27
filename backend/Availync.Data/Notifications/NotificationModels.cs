using Availync.Data.Marketplace;

namespace Availync.Data.Notifications;

public static class NotificationEventTypes
{
    public const string RequestCreated = "RequestCreated";
    public const string NewRequestOpportunity = "NewRequestOpportunity";
    public const string RequestUpdated = "RequestUpdated";
    public const string RequestCancelled = "RequestCancelled";
    public const string RequestCreatedAdmin = "RequestCreatedAdmin";

    public const string OfferSubmitted = "OfferSubmitted";
    public const string OfferReceived = "OfferReceived";
    public const string CounterOfferReceived = "CounterOfferReceived";
    public const string OfferAccepted = "OfferAccepted";
    public const string OfferRejected = "OfferRejected";
    public const string OfferWithdrawn = "OfferWithdrawn";
    public const string NegotiationClosed = "NegotiationClosed";

    public const string InspectionProposed = "InspectionProposed";
    public const string InspectionAccepted = "InspectionAccepted";
    public const string InspectionRejected = "InspectionRejected";
    public const string InspectionCancelled = "InspectionCancelled";
    public const string InspectionStarted = "InspectionStarted";
    public const string InspectionCompleted = "InspectionCompleted";
    public const string FinalOfferReceived = "FinalOfferReceived";
    public const string FinalOfferSubmitted = "FinalOfferSubmitted";

    public const string JobCreated = "JobCreated";
    public const string JobCreatedAdmin = "JobCreatedAdmin";
    public const string JobStarted = "JobStarted";
    public const string JobCompleted = "JobCompleted";
    public const string JobCompletedAdmin = "JobCompletedAdmin";
    public const string JobCancelled = "JobCancelled";

    public const string ReviewReceived = "ReviewReceived";
    public const string ReviewModerated = "ReviewModerated";

    public const string AccountSuspended = "AccountSuspended";
    public const string AccountReactivated = "AccountReactivated";
    public const string ProviderStatusChanged = "ProviderStatusChanged";
    public const string ConversationReported = "ConversationReported";
    public const string ConversationReportConfirmed = "ConversationReportConfirmed";

    public const string NewMessage = "NewMessage";

    public static bool IsEssentialSecurityOrModeration(string eventType) =>
        eventType is AccountSuspended
            or AccountReactivated
            or ProviderStatusChanged
            or ConversationReported
            or ConversationReportConfirmed
            or ReviewModerated;
}

public sealed record NotificationDto(
    int NotificationId,
    int RecipientUserId,
    string EventType,
    string Title,
    string Description,
    string? RelatedEntityType,
    int? RelatedEntityId,
    bool IsRead,
    DateTime CreatedAtUtc,
    DateTime? ReadAtUtc,
    DateTime? ExpiresAtUtc,
    string? Audience = null);

public sealed record NotificationPreferencesDto(
    int UserId,
    bool InAppEnabled,
    bool RequestUpdatesEnabled,
    bool OfferUpdatesEnabled,
    bool JobUpdatesEnabled,
    bool MessageAlertsEnabled,
    bool ReviewAlertsEnabled,
    DateTime UpdatedAtUtc);

public sealed record UpdateNotificationPreferencesCommand(
    bool InAppEnabled,
    bool RequestUpdatesEnabled,
    bool OfferUpdatesEnabled,
    bool JobUpdatesEnabled,
    bool MessageAlertsEnabled,
    bool ReviewAlertsEnabled);

public sealed record CreateNotificationCommand(
    int RecipientUserId,
    string EventType,
    string Title,
    string Description,
    string? RelatedEntityType = null,
    int? RelatedEntityId = null,
    string? DedupeKey = null,
    bool IsEssential = false);

public sealed record OutboxDispatchItem(
    long OutboxId,
    int NotificationId,
    int RecipientUserId,
    string EventType,
    string Title,
    string Description,
    string? RelatedEntityType,
    int? RelatedEntityId,
    DateTime CreatedAtUtc,
    int RetryCount,
    int MaxRetries);
