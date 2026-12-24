using System.Text.Json;

namespace Availync.Api.AI;

public enum LlmFailureKind
{
    NotConfigured,
    InvalidConfiguration,
    RateLimited,
    Timeout,
    Unreachable,
    TransientError,
    InvalidOutput,
    BudgetExceeded,
    PolicyRejected
}

public sealed class LlmCallException : Exception
{
    public LlmCallException(string providerName, LlmFailureKind kind, string message, Exception? inner = null)
        : base(message, inner)
    {
        ProviderName = providerName;
        Kind = kind;
    }

    public string ProviderName { get; }
    public LlmFailureKind Kind { get; }

    public bool IsRecoverableForFallback => Kind is
        LlmFailureKind.NotConfigured or
        LlmFailureKind.RateLimited or
        LlmFailureKind.Timeout or
        LlmFailureKind.Unreachable or
        LlmFailureKind.TransientError or
        LlmFailureKind.InvalidOutput;
}

public sealed record LlmChatMessage(string Role, string Content);

public sealed record LlmChatRequest(
    string SystemPrompt,
    IReadOnlyList<LlmChatMessage> Messages,
    double? Temperature = null,
    int? MaxOutputTokens = null,
    string? RequestId = null,
    string? AccountKey = null);

public sealed record LlmChatResponse(
    string Content,
    string ProviderUsed,
    string ModelUsed,
    bool FallbackUsed = false,
    string? FallbackReason = null,
    int InputTokens = 0,
    int OutputTokens = 0);

public sealed record LlmStructuredRequest(
    string SystemPrompt,
    string UserPrompt,
    JsonElement? JsonSchema = null,
    double? Temperature = null,
    int? MaxOutputTokens = null,
    string? RequestId = null,
    string? AccountKey = null);

public sealed record LlmJsonResult(
    string RawJson,
    int InputTokens = 0,
    int OutputTokens = 0);

public sealed record LlmStructuredResponse<T>(
    T Data,
    string RawJson,
    string ProviderUsed,
    string ModelUsed,
    bool FallbackUsed = false,
    string? FallbackReason = null,
    int InputTokens = 0,
    int OutputTokens = 0);

public sealed record LlmProviderHealth(
    string ProviderName,
    bool Configured,
    bool Available,
    string Model,
    string StatusMessage);

public interface ILlmProvider
{
    string ProviderName { get; }
    bool IsConfigured { get; }
    string ModelName { get; }

    Task<LlmChatResponse> CompleteChatAsync(LlmChatRequest request, CancellationToken ct = default);

    Task<LlmJsonResult> CompleteJsonAsync(LlmStructuredRequest request, CancellationToken ct = default);

    Task<LlmProviderHealth> CheckHealthAsync(CancellationToken ct = default);
}
