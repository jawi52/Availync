namespace Availync.Api.AI;

public sealed record AssistantChatRequest(
    string Message,
    string? ConversationId = null,
    string? CurrentRoute = null,
    string? GuestSessionId = null,
    double? CustomerLatitude = null,
    double? CustomerLongitude = null,
    string? RequestId = null);

public sealed record AssistantActionLink(
    string Label,
    string Route,
    string Kind = "navigate");

public sealed record AssistantTurnDto(
    string Role,
    string Content,
    DateTimeOffset TimestampUtc,
    string? ProviderUsed = null,
    bool FallbackUsed = false);

public sealed record AssistantChatResponse(
    string ConversationId,
    string Reply,
    string ProviderUsed,
    string ModelUsed,
    bool FallbackUsed,
    string? FallbackReason,
    IReadOnlyList<AssistantActionLink> SuggestedActions,
    object? AttachedSearchResults = null,
    DateTimeOffset TimestampUtc = default);

public sealed record AssistantHistoryResponse(
    string ConversationId,
    IReadOnlyList<AssistantTurnDto> Messages);
