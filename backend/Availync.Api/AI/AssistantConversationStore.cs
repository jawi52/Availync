using System.Collections.Concurrent;

namespace Availync.Api.AI;

public sealed class AssistantSession
{
    public string ConversationId { get; init; } = string.Empty;
    public string OwnerKey { get; init; } = string.Empty;
    public object SyncRoot { get; } = new();
    public List<AssistantTurnDto> Turns { get; } = new();
    public string? RollingSummary { get; set; }
    public string? PendingCategoryHint { get; set; }
    public string? PendingLocationHint { get; set; }
    public decimal? PendingBudgetHint { get; set; }
    public DateTimeOffset LastUpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AssistantConversationStore
{
    private const int MaxStoredTurns = 14;
    private const int MaxSessions = 500;
    private readonly ConcurrentDictionary<string, AssistantSession> _sessions = new();

    public AssistantSession GetOrCreate(string? requestedConversationId, string ownerKey)
    {
        PruneIfNeeded();

        if (!string.IsNullOrWhiteSpace(requestedConversationId) &&
            _sessions.TryGetValue(requestedConversationId.Trim(), out var existing))
        {
            if (!existing.OwnerKey.Equals(ownerKey, StringComparison.Ordinal))
            {
                // Isolate conversations strictly by owner; never leak another user's session.
                throw new UnauthorizedAccessException("Conversation does not belong to the current caller.");
            }
            existing.LastUpdatedUtc = DateTimeOffset.UtcNow;
            return existing;
        }

        var id = string.IsNullOrWhiteSpace(requestedConversationId)
            ? Guid.NewGuid().ToString("N")
            : requestedConversationId.Trim();

        var created = new AssistantSession
        {
            ConversationId = id,
            OwnerKey = ownerKey,
            LastUpdatedUtc = DateTimeOffset.UtcNow
        };
        _sessions[id] = created;
        return created;
    }

    public IReadOnlyList<AssistantTurnDto> GetHistory(string conversationId, string ownerKey)
    {
        if (!_sessions.TryGetValue(conversationId, out var session))
            return Array.Empty<AssistantTurnDto>();

        if (!session.OwnerKey.Equals(ownerKey, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Conversation does not belong to the current caller.");

        lock (session.SyncRoot)
        {
            return session.Turns.ToList();
        }
    }

    public bool Clear(string conversationId, string ownerKey)
    {
        if (!_sessions.TryGetValue(conversationId, out var session))
            return false;

        if (!session.OwnerKey.Equals(ownerKey, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Conversation does not belong to the current caller.");

        return _sessions.TryRemove(conversationId, out _);
    }

    public void AppendTurn(AssistantSession session, AssistantTurnDto turn)
    {
        lock (session.SyncRoot)
        {
            session.Turns.Add(turn);
            session.LastUpdatedUtc = DateTimeOffset.UtcNow;

            if (session.Turns.Count > MaxStoredTurns)
            {
                var overflow = session.Turns.Take(session.Turns.Count - MaxStoredTurns).ToList();
                session.Turns.RemoveRange(0, overflow.Count);

                var snippet = string.Join(" | ", overflow.Select(t => $"{t.Role}: {Truncate(t.Content, 80)}"));
                session.RollingSummary = string.IsNullOrWhiteSpace(session.RollingSummary)
                    ? snippet
                    : Truncate($"{session.RollingSummary} | {snippet}", 480);
            }
        }
    }

    private void PruneIfNeeded()
    {
        if (_sessions.Count < MaxSessions) return;
        var cutoff = DateTimeOffset.UtcNow.AddHours(-6);
        foreach (var kv in _sessions)
        {
            if (kv.Value.LastUpdatedUtc < cutoff)
                _sessions.TryRemove(kv.Key, out _);
        }
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "...";
}
