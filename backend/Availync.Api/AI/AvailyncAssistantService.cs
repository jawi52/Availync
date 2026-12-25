using System.Text;
using System.Text.RegularExpressions;
using Availync.Api.Auth;

namespace Availync.Api.AI;

public interface IAvailyncAssistantService
{
    Task<AssistantChatResponse> ChatAsync(AssistantChatRequest request, string ownerKey, CancellationToken ct = default);
    IReadOnlyList<AssistantTurnDto> GetHistory(string conversationId, string ownerKey);
    bool ClearConversation(string conversationId, string ownerKey);
}

public sealed partial class AvailyncAssistantService : IAvailyncAssistantService
{
    private readonly AssistantConversationStore _store;
    private readonly AvailyncSystemContextProvider _contextProvider;
    private readonly ILlmProviderResolver _llm;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<AvailyncAssistantService> _logger;
    private readonly Microsoft.Extensions.Options.IOptionsMonitor<AiOptions>? _options;

    public AvailyncAssistantService(
        AssistantConversationStore store,
        AvailyncSystemContextProvider contextProvider,
        ILlmProviderResolver llm,
        ICurrentUser currentUser,
        ILogger<AvailyncAssistantService> logger,
        Microsoft.Extensions.Options.IOptionsMonitor<AiOptions>? options = null)
    {
        _store = store;
        _contextProvider = contextProvider;
        _llm = llm;
        _currentUser = currentUser;
        _logger = logger;
        _options = options;
    }

    public IReadOnlyList<AssistantTurnDto> GetHistory(string conversationId, string ownerKey) =>
        _store.GetHistory(conversationId, ownerKey);

    public bool ClearConversation(string conversationId, string ownerKey) =>
        _store.Clear(conversationId, ownerKey);

    public async Task<AssistantChatResponse> ChatAsync(
        AssistantChatRequest request,
        string ownerKey,
        CancellationToken ct = default)
    {
        var userText = request.Message?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(userText))
            throw new ArgumentException("Message cannot be empty.", nameof(request));

        var session = _store.GetOrCreate(request.ConversationId, ownerKey);
        var now = DateTimeOffset.UtcNow;

        // Enforce Availync-only purpose policy & injection guard BEFORE consuming paid AI tokens
        var policy = AiPurposePolicyGuard.EvaluateChatMessage(userText);
        if (!policy.Allowed)
        {
            var safeRefusal = policy.RefusalReason ?? "I can only assist with Availync marketplace questions and local service discovery.";
            _store.AppendTurn(session, new AssistantTurnDto("user", userText, now));
            _store.AppendTurn(session, new AssistantTurnDto("assistant", safeRefusal, DateTimeOffset.UtcNow, "PolicyGuard"));
            return new AssistantChatResponse(
                session.ConversationId,
                safeRefusal,
                "PolicyGuard",
                "rule-based",
                false,
                null,
                BuildSuggestedActions(request.CurrentRoute, null),
                null,
                DateTimeOffset.UtcNow);
        }

        var systemPrompt = await _contextProvider.BuildSystemContextAsync(request.CurrentRoute, ct);
        var fullSystemPrompt = new StringBuilder(systemPrompt);

        if (!string.IsNullOrWhiteSpace(session.RollingSummary))
        {
            fullSystemPrompt.AppendLine();
            fullSystemPrompt.AppendLine($"EARLIER CONVERSATION SUMMARY: {session.RollingSummary}");
        }

        var maxInputTokens = _options?.CurrentValue.Limits.ChatMaxInputTokens ?? 1600;
        var maxInputChars = Math.Max(400, maxInputTokens * 4);
        var maxOutputTokens = _options?.CurrentValue.Limits.ChatMaxOutputTokens ?? 768;

        List<LlmChatMessage> llmMessages;
        lock (session.SyncRoot)
        {
            llmMessages = session.Turns
                .TakeLast(10)
                .Select(t => new LlmChatMessage(t.Role, t.Content))
                .ToList();
        }
        llmMessages.Add(new LlmChatMessage("user", userText));

        // Trim older history turns first if estimated characters exceed configured chat token budget
        while (llmMessages.Count > 1 && llmMessages.Sum(m => m.Content.Length) > maxInputChars)
        {
            llmMessages.RemoveAt(0);
        }
        if (llmMessages[^1].Content.Length > maxInputChars)
        {
            llmMessages[^1] = llmMessages[^1] with { Content = llmMessages[^1].Content[..maxInputChars] };
        }

        _store.AppendTurn(session, new AssistantTurnDto("user", userText, now));

        try
        {
            var llmResponse = await _llm.CompleteChatAsync(
                new LlmChatRequest(
                    fullSystemPrompt.ToString(),
                    llmMessages,
                    MaxOutputTokens: maxOutputTokens,
                    RequestId: request.RequestId,
                    AccountKey: ownerKey),
                ct);

            var cleanReply = SanitizeAssistantReply(llmResponse.Content);
            var replyTime = DateTimeOffset.UtcNow;

            _store.AppendTurn(session, new AssistantTurnDto(
                "assistant",
                cleanReply,
                replyTime,
                llmResponse.ProviderUsed,
                llmResponse.FallbackUsed));

            return new AssistantChatResponse(
                session.ConversationId,
                cleanReply,
                llmResponse.ProviderUsed,
                llmResponse.ModelUsed,
                llmResponse.FallbackUsed,
                llmResponse.FallbackReason,
                BuildSuggestedActions(request.CurrentRoute, null),
                null,
                replyTime);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is LlmCallException or OperationCanceledException)
        {
            _logger.LogWarning(ex, "AI providers unavailable for assistant chat.");
            var graceful = ex is LlmCallException { Kind: LlmFailureKind.BudgetExceeded }
                ? "The AI assistant has reached its configured usage budget right now. You can still use Availync's Search, Explore, and Request pages directly."
                : "The AI assistant is temporarily unavailable right now because our primary and fallback AI services could not be reached. You can still use Availync's Search, Explore, and Request pages directly.";
            var replyTime = DateTimeOffset.UtcNow;
            _store.AppendTurn(session, new AssistantTurnDto("assistant", graceful, replyTime, "Unavailable"));

            return new AssistantChatResponse(
                session.ConversationId,
                graceful,
                "Unavailable",
                "none",
                false,
                ex.Message,
                BuildSuggestedActions(request.CurrentRoute, null),
                null,
                replyTime);
        }
    }

    /* Provider discovery is intentionally handled only by /api/ai/search + the DSA engine. */

    private IReadOnlyList<AssistantActionLink> BuildSuggestedActions(
        string? currentRoute,
        ExtractedSearchParamsDto? extracted)
    {
        var actions = new List<AssistantActionLink>();

        if (extracted is { CategoryId: > 0 } && (extracted.Latitude.HasValue || !string.IsNullOrWhiteSpace(extracted.CityName)))
        {
            var qs = new List<string> { $"categoryId={extracted.CategoryId}" };
            if (!string.IsNullOrWhiteSpace(extracted.CityName))
                qs.Add($"city={Uri.EscapeDataString(extracted.CityName)}");
            if (!string.IsNullOrWhiteSpace(extracted.AreaName))
                qs.Add($"area={Uri.EscapeDataString(extracted.AreaName)}");
            if (extracted.Budget?.Maximum is decimal b)
                qs.Add($"budget={b}");
            if (extracted.SearchRadiusKm > 0)
                qs.Add($"radiusKm={extracted.SearchRadiusKm}");

            actions.Add(new AssistantActionLink(
                $"View {extracted.CategoryName} Results",
                $"/search?{string.Join("&", qs)}",
                "search"));
        }

        if (_currentUser.UserId is not null)
        {
            var isProvider = _currentUser.Roles.Any(r => r.Equals("Provider", StringComparison.OrdinalIgnoreCase));
            if (isProvider && currentRoute?.StartsWith("/provider", StringComparison.OrdinalIgnoreCase) == true)
            {
                actions.Add(new AssistantActionLink("Provider Requests", "/provider/requests"));
                actions.Add(new AssistantActionLink("Availability", "/provider/availability"));
            }
            else
            {
                actions.Add(new AssistantActionLink("New Service Request", "/request/new"));
                actions.Add(new AssistantActionLink("My Requests", "/customer/requests"));
            }
        }
        else
        {
            actions.Add(new AssistantActionLink("Browse Categories", "/explore"));
            actions.Add(new AssistantActionLink("Search Pros", "/search"));
        }

        return actions.Take(3).ToList();
    }

    private static bool IsPromptInjectionOrSecretProbe(string input) =>
        AiPurposePolicyGuard.IsInjectionOrSecretProbe(input);

    private static string SanitizeAssistantReply(string reply)
    {
        // Strip accidental secret-like tokens if ever echoed
        return Regex.Replace(reply, @"AIza[0-9A-Za-z\-_]{20,}|xai-[0-9A-Za-z\-_]{20,}|AQ\.[0-9A-Za-z\-_]{20,}", "[REDACTED]");
    }

    [GeneratedRegex(@"\b(find|search|need|looking for|book|hire|near|chahiye|chahie|dhund|karwani|karwana|plumber|electrician|mechanic|carpenter|painter|tiler|tutor|designer|technician|under\s+\d+|less\s+than\s+\d+|johar town|gulberg|lahore|karachi|islamabad)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SearchIntentRegex();
}
