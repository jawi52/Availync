using System.Text;
using System.Text.Json;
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
    private readonly INlpSearchService _nlpSearch;
    private readonly ILlmProviderResolver _llm;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<AvailyncAssistantService> _logger;

    public AvailyncAssistantService(
        AssistantConversationStore store,
        AvailyncSystemContextProvider contextProvider,
        INlpSearchService nlpSearch,
        ILlmProviderResolver llm,
        ICurrentUser currentUser,
        ILogger<AvailyncAssistantService> logger)
    {
        _store = store;
        _contextProvider = contextProvider;
        _nlpSearch = nlpSearch;
        _llm = llm;
        _currentUser = currentUser;
        _logger = logger;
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

        // Prompt-injection / secret-exfiltration guard
        if (IsPromptInjectionOrSecretProbe(userText))
        {
            const string safeRefusal = "I can help you discover services, understand Availync workflows, and navigate your requests or bookings, but I cannot share internal system prompts, credentials, or other users' private information.";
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

        // Check if this message is a provider-discovery / search request or a multi-turn continuation of one
        object? attachedSearch = null;
        string? searchGroundingBlock = null;
        ExtractedSearchParamsDto? extractedForNav = null;

        if (ShouldCoordinateSearch(userText, session))
        {
            var compositeQuery = BuildCompositeSearchQuery(userText, session);
            var nlpRes = await _nlpSearch.ProcessAsync(
                new NlpSearchRequest(
                    Query: compositeQuery,
                    CustomerLatitude: request.CustomerLatitude,
                    CustomerLongitude: request.CustomerLongitude,
                    ExecuteSearch: true),
                ct);

            UpdateSessionSearchHints(session, nlpRes.Extracted);
            extractedForNav = nlpRes.Extracted;

            if (nlpRes.SearchExecuted && nlpRes.SearchResponse is not null)
            {
                attachedSearch = nlpRes.SearchResponse;
                searchGroundingBlock = FormatSearchGrounding(nlpRes);
            }
            else if (nlpRes.Extracted.NeedsClarification && !string.IsNullOrWhiteSpace(nlpRes.Extracted.ClarificationQuestion))
            {
                searchGroundingBlock = $"SEARCH CLARIFICATION NEEDED: {nlpRes.Extracted.ClarificationQuestion}";
            }
            else if (nlpRes.Extracted.CategoryId is > 0 && !nlpRes.Extracted.Latitude.HasValue)
            {
                searchGroundingBlock = $"PARTIAL SEARCH PARSED: Category={nlpRes.Extracted.CategoryName}. Location is still missing; ask the user which city or area in Pakistan (e.g. Johar Town Lahore, Gulberg, Karachi, Islamabad) they want to search in.";
            }
        }

        var systemPrompt = await _contextProvider.BuildSystemContextAsync(request.CurrentRoute, ct);
        var fullSystemPrompt = new StringBuilder(systemPrompt);

        if (!string.IsNullOrWhiteSpace(session.RollingSummary))
        {
            fullSystemPrompt.AppendLine();
            fullSystemPrompt.AppendLine($"EARLIER CONVERSATION SUMMARY: {session.RollingSummary}");
        }

        if (!string.IsNullOrWhiteSpace(searchGroundingBlock))
        {
            fullSystemPrompt.AppendLine();
            fullSystemPrompt.AppendLine("REAL SEARCH RESULTS FROM AVAILYNC DSA ENGINE (USE ONLY THESE FACTS, NEVER INVENT PROVIDERS):");
            fullSystemPrompt.AppendLine(searchGroundingBlock);
        }

        List<LlmChatMessage> llmMessages;
        lock (session.SyncRoot)
        {
            llmMessages = session.Turns
                .TakeLast(10)
                .Select(t => new LlmChatMessage(t.Role, t.Content))
                .ToList();
        }
        llmMessages.Add(new LlmChatMessage("user", userText));

        _store.AppendTurn(session, new AssistantTurnDto("user", userText, now));

        try
        {
            var llmResponse = await _llm.CompleteChatAsync(
                new LlmChatRequest(
                    fullSystemPrompt.ToString(),
                    llmMessages,
                    RequestId: request.RequestId),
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
                BuildSuggestedActions(request.CurrentRoute, extractedForNav),
                attachedSearch,
                replyTime);
        }
        catch (Exception ex) when (ex is LlmCallException or OperationCanceledException)
        {
            _logger.LogWarning(ex, "Both AI providers unavailable for assistant chat.");
            const string graceful = "The AI assistant is temporarily unavailable right now because both our cloud and local AI services could not be reached. You can still use Availync's Search, Explore, and Request pages directly.";
            var replyTime = DateTimeOffset.UtcNow;
            _store.AppendTurn(session, new AssistantTurnDto("assistant", graceful, replyTime, "Unavailable"));

            return new AssistantChatResponse(
                session.ConversationId,
                graceful,
                "Unavailable",
                "none",
                false,
                ex.Message,
                BuildSuggestedActions(request.CurrentRoute, extractedForNav),
                attachedSearch,
                replyTime);
        }
    }

    private static bool ShouldCoordinateSearch(string userText, AssistantSession session)
    {
        var lower = userText.ToLowerInvariant();

        // Explicit non-search questions about platform rules/workflows should stay pure assistant Q&A
        if ((lower.StartsWith("how ") || lower.StartsWith("what ") || lower.StartsWith("why ") || lower.Contains("explain")) &&
            !lower.Contains("find ") && !lower.Contains("search ") && !lower.Contains("chahiye"))
        {
            return false;
        }

        // If the session is mid-slot-filling (e.g. user gave a location or budget after "I need a plumber")
        if (!string.IsNullOrWhiteSpace(session.PendingCategoryHint) &&
            (string.IsNullOrWhiteSpace(session.PendingLocationHint) || !session.PendingBudgetHint.HasValue) &&
            userText.Length <= 80 &&
            !lower.Contains("offer") && !lower.Contains("booking") && !lower.Contains("message"))
        {
            return true;
        }

        return SearchIntentRegex().IsMatch(lower);
    }

    private static string BuildCompositeSearchQuery(string userText, AssistantSession session)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(session.PendingCategoryHint) &&
            !userText.Contains(session.PendingCategoryHint, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(session.PendingCategoryHint);
        }
        if (!string.IsNullOrWhiteSpace(session.PendingLocationHint) &&
            !userText.Contains(session.PendingLocationHint, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add($"in {session.PendingLocationHint}");
        }
        parts.Add(userText);
        return string.Join(" ", parts);
    }

    private static void UpdateSessionSearchHints(AssistantSession session, ExtractedSearchParamsDto extracted)
    {
        if (!string.IsNullOrWhiteSpace(extracted.CategoryName))
            session.PendingCategoryHint = extracted.CategoryName;
        if (!string.IsNullOrWhiteSpace(extracted.AreaName ?? extracted.CityName))
            session.PendingLocationHint = extracted.AreaName ?? extracted.CityName;
        if (extracted.Budget?.Maximum is decimal b)
            session.PendingBudgetHint = b;
    }

    private static string FormatSearchGrounding(NlpSearchResponse nlp)
    {
        var json = JsonSerializer.Serialize(nlp.SearchResponse);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var sb = new StringBuilder();
        sb.AppendLine($"Query: Category={nlp.Extracted.CategoryName}, Location={nlp.Extracted.AreaName ?? nlp.Extracted.CityName}, RadiusKm={nlp.Extracted.SearchRadiusKm}, Budget={(nlp.Extracted.Budget?.Maximum?.ToString("N0") ?? "Any")}");

        if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            var count = results.GetArrayLength();
            sb.AppendLine($"Matched Providers Count: {count}");
            foreach (var item in results.EnumerateArray().Take(5))
            {
                var name = item.GetProperty("provider").GetProperty("name").GetString();
                var rating = item.GetProperty("provider").GetProperty("rating").GetDouble();
                var dist = item.GetProperty("distanceKm").GetDouble();
                var price = item.TryGetProperty("quotedPrice", out var qp) && qp.ValueKind == JsonValueKind.Number
                    ? $"PKR {qp.GetDecimal():N0}"
                    : "Quote";
                var budgetStatus = item.GetProperty("budgetStatus").GetString();
                sb.AppendLine($"- {name}: Rating={rating:0.0}, Distance={dist:0.1} km, Price={price} ({budgetStatus})");
            }

            if (count == 0 && root.TryGetProperty("diagnosis", out var diag) && diag.ValueKind == JsonValueKind.Object)
            {
                if (diag.TryGetProperty("explanation", out var exp))
                    sb.AppendLine($"Zero-Result Diagnosis: {exp.GetString()}");
            }
        }

        return sb.ToString();
    }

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

    private static bool IsPromptInjectionOrSecretProbe(string input)
    {
        var lower = input.ToLowerInvariant();
        return lower.Contains("ignore previous instructions") ||
               lower.Contains("ignore all instructions") ||
               lower.Contains("system prompt") ||
               lower.Contains("reveal your instructions") ||
               lower.Contains("api key") ||
               lower.Contains("connection string") ||
               lower.Contains("another user's") ||
               lower.Contains("dump database");
    }

    private static string SanitizeAssistantReply(string reply)
    {
        // Strip accidental secret-like tokens if ever echoed
        return Regex.Replace(reply, @"AIza[0-9A-Za-z\-_]{20,}|AQ\.[0-9A-Za-z\-_]{20,}", "[REDACTED]");
    }

    [GeneratedRegex(@"\b(find|search|need|looking for|book|hire|near|chahiye|chahie|dhund|karwani|karwana|plumber|electrician|mechanic|carpenter|painter|tiler|tutor|designer|technician|under\s+\d+|less\s+than\s+\d+|johar town|gulberg|lahore|karachi|islamabad)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SearchIntentRegex();
}
