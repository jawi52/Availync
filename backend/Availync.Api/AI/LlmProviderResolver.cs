using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Availync.Api.AI;

public interface ILlmProviderResolver
{
    Task<LlmChatResponse> CompleteChatAsync(LlmChatRequest request, CancellationToken ct = default);
    Task<LlmStructuredResponse<T>> ExtractStructuredAsync<T>(LlmStructuredRequest request, CancellationToken ct = default);
}

public sealed class LlmProviderResolver : ILlmProviderResolver
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly GeminiLlmProvider _gemini;
    private readonly GroqLlmProvider _groq;
    private readonly IOptionsMonitor<AiOptions> _options;
    private readonly IAiUsageTracker _usageTracker;
    private readonly ILogger<LlmProviderResolver> _logger;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _inFlightRequests = new();
    private long _geminiBlockedUntilTicks;
    private long _groqBlockedUntilTicks;
    private string? _lastGeminiFailureReason;
    private string? _lastGroqFailureReason;

    private string? _runtimePreferredProviderOverride;
    private bool? _runtimeAutoFallbackOverride;

    public LlmProviderResolver(
        GeminiLlmProvider gemini,
        GroqLlmProvider groq,
        IOptionsMonitor<AiOptions> options,
        IAiUsageTracker usageTracker,
        ILogger<LlmProviderResolver> logger)
    {
        _gemini = gemini;
        _groq = groq;
        _options = options;
        _usageTracker = usageTracker;
        _logger = logger;
    }

    public string EffectivePreferredProvider =>
        _runtimePreferredProviderOverride ?? _options.CurrentValue.PreferredProvider;

    public bool EffectiveAutoFallbackEnabled =>
        _runtimeAutoFallbackOverride ?? _options.CurrentValue.AutoFallbackEnabled;

    public void SetRuntimeRouting(string? preferredProvider, bool? autoFallbackEnabled)
    {
        if (!string.IsNullOrWhiteSpace(preferredProvider))
        {
            if (!preferredProvider.Equals("Gemini", StringComparison.OrdinalIgnoreCase) &&
                !preferredProvider.Equals("Groq", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Preferred provider must be 'Gemini' or 'Groq'.", nameof(preferredProvider));
            }
            _runtimePreferredProviderOverride = preferredProvider.Equals("Groq", StringComparison.OrdinalIgnoreCase)
                ? "Groq"
                : "Gemini";
        }

        if (autoFallbackEnabled.HasValue)
        {
            _runtimeAutoFallbackOverride = autoFallbackEnabled.Value;
        }
    }

    public async Task<LlmChatResponse> CompleteChatAsync(LlmChatRequest request, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await _usageTracker.EnsureHydratedAsync(ct);
        var estimatedTokens = Math.Max(16, (request.SystemPrompt.Length + request.Messages.Sum(m => m.Content.Length)) / 4 + (request.MaxOutputTokens ?? 512));
        using var budgetLease = _usageTracker.ReserveBudget(estimatedTokens, out _);

        using var guard = AcquireRequestGuard(request.RequestId);

        var (primary, fallback, skipReason) = SelectProviders();
        try
        {
            var response = await primary.CompleteChatAsync(request, ct);
            MarkHealthy(primary);
            bool usedAsFallback = !ReferenceEquals(primary, PreferredProviderInstance());
            await budgetLease.CommitAsync(response.ProviderUsed, response.InputTokens, response.OutputTokens, usedAsFallback, request.AccountKey, ct);

            return response with
            {
                FallbackUsed = usedAsFallback && PreferredProviderInstance().IsConfigured,
                FallbackReason = skipReason
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (LlmCallException ex) when (ex.IsRecoverableForFallback && fallback is not null && EffectiveAutoFallbackEnabled)
        {
            TripCircuit(primary, ex.Message);
            _usageTracker.RecordFailure(primary.ProviderName);
            _logger.LogWarning("Primary LLM provider {Primary} failed ({Kind}): {Reason}. Falling back to {Fallback}.",
                primary.ProviderName, ex.Kind, ex.Message, fallback.ProviderName);

            try
            {
                var fbResponse = await fallback.CompleteChatAsync(request, ct);
                MarkHealthy(fallback);
                await budgetLease.CommitAsync(fbResponse.ProviderUsed, fbResponse.InputTokens, fbResponse.OutputTokens, fallbackUsed: true, request.AccountKey, ct);
                return fbResponse with
                {
                    FallbackUsed = true,
                    FallbackReason = ex.Message
                };
            }
            catch (LlmCallException fbEx)
            {
                TripCircuit(fallback, fbEx.Message);
                _usageTracker.RecordFailure(fallback.ProviderName);
                throw;
            }
        }
        catch (LlmCallException ex)
        {
            if (ex.Kind is not LlmFailureKind.PolicyRejected and not LlmFailureKind.BudgetExceeded)
            {
                TripCircuit(primary, ex.Message);
                _usageTracker.RecordFailure(primary.ProviderName);
            }
            throw;
        }
    }

    public async Task<LlmStructuredResponse<T>> ExtractStructuredAsync<T>(
        LlmStructuredRequest request,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await _usageTracker.EnsureHydratedAsync(ct);
        var estimatedTokens = Math.Max(16, (request.SystemPrompt.Length + request.UserPrompt.Length) / 4 + (request.MaxOutputTokens ?? 384));
        using var budgetLease = _usageTracker.ReserveBudget(estimatedTokens, out _);

        using var guard = AcquireRequestGuard(request.RequestId);

        var (primary, fallback, skipReason) = SelectProviders();
        try
        {
            var jsonResult = await primary.CompleteJsonAsync(request, ct);
            var parsed = ParseJsonWithRepair<T>(jsonResult.RawJson, primary.ProviderName);
            MarkHealthy(primary);
            bool usedAsFallback = !ReferenceEquals(primary, PreferredProviderInstance());
            await budgetLease.CommitAsync(primary.ProviderName, jsonResult.InputTokens, jsonResult.OutputTokens, usedAsFallback, request.AccountKey, ct);

            return new LlmStructuredResponse<T>(
                parsed,
                jsonResult.RawJson,
                primary.ProviderName,
                primary.ModelName,
                FallbackUsed: usedAsFallback && PreferredProviderInstance().IsConfigured,
                FallbackReason: skipReason,
                InputTokens: jsonResult.InputTokens,
                OutputTokens: jsonResult.OutputTokens);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (LlmCallException ex) when (ex.IsRecoverableForFallback && fallback is not null && EffectiveAutoFallbackEnabled)
        {
            TripCircuit(primary, ex.Message);
            _usageTracker.RecordFailure(primary.ProviderName);
            _logger.LogWarning("Primary LLM structured extraction {Primary} failed ({Kind}): {Reason}. Falling back to {Fallback}.",
                primary.ProviderName, ex.Kind, ex.Message, fallback.ProviderName);

            try
            {
                var jsonResult = await fallback.CompleteJsonAsync(request, ct);
                var parsed = ParseJsonWithRepair<T>(jsonResult.RawJson, fallback.ProviderName);
                MarkHealthy(fallback);
                await budgetLease.CommitAsync(fallback.ProviderName, jsonResult.InputTokens, jsonResult.OutputTokens, fallbackUsed: true, request.AccountKey, ct);

                return new LlmStructuredResponse<T>(
                    parsed,
                    jsonResult.RawJson,
                    fallback.ProviderName,
                    fallback.ModelName,
                    FallbackUsed: true,
                    FallbackReason: ex.Message,
                    InputTokens: jsonResult.InputTokens,
                    OutputTokens: jsonResult.OutputTokens);
            }
            catch (LlmCallException fbEx)
            {
                TripCircuit(fallback, fbEx.Message);
                _usageTracker.RecordFailure(fallback.ProviderName);
                throw;
            }
        }
        catch (LlmCallException ex)
        {
            if (ex.Kind is not LlmFailureKind.PolicyRejected and not LlmFailureKind.BudgetExceeded)
            {
                TripCircuit(primary, ex.Message);
                _usageTracker.RecordFailure(primary.ProviderName);
            }
            throw;
        }
    }

    private ILlmProvider PreferredProviderInstance() =>
        EffectivePreferredProvider.Equals("Groq", StringComparison.OrdinalIgnoreCase)
            ? _groq
            : _gemini;

    private (ILlmProvider Primary, ILlmProvider? Fallback, string? SkipReason) SelectProviders()
    {
        var preferGroq = EffectivePreferredProvider.Equals("Groq", StringComparison.OrdinalIgnoreCase);
        var autoFallback = EffectiveAutoFallbackEnabled;

        ILlmProvider preferred = preferGroq ? _groq : _gemini;
        ILlmProvider secondary = preferGroq ? _gemini : _groq;

        if (!preferred.IsConfigured)
        {
            if (autoFallback && secondary.IsConfigured)
            {
                return (secondary, null, $"{preferred.ProviderName} API key is not configured.");
            }
            return (preferred, autoFallback ? secondary : null, null);
        }

        if (IsProviderInCooldown(preferred, out var cooldownReason) && autoFallback && secondary.IsConfigured && !IsProviderInCooldown(secondary, out _))
        {
            return (secondary, preferred, cooldownReason);
        }

        return (preferred, autoFallback ? secondary : null, null);
    }

    private bool IsProviderInCooldown(ILlmProvider provider, out string? reason)
    {
        var nowTicks = DateTimeOffset.UtcNow.UtcTicks;
        if (ReferenceEquals(provider, _gemini))
        {
            reason = _lastGeminiFailureReason ?? "Gemini temporarily cooling down after a failure.";
            return Interlocked.Read(ref _geminiBlockedUntilTicks) > nowTicks;
        }
        reason = _lastGroqFailureReason ?? "Groq temporarily cooling down after a failure.";
        return Interlocked.Read(ref _groqBlockedUntilTicks) > nowTicks;
    }

    private void TripCircuit(ILlmProvider provider, string reason)
    {
        var cooldown = Math.Clamp(_options.CurrentValue.CircuitBreakerSeconds, 10, 300);
        var until = DateTimeOffset.UtcNow.AddSeconds(cooldown).UtcTicks;
        if (ReferenceEquals(provider, _gemini))
        {
            Interlocked.Exchange(ref _geminiBlockedUntilTicks, until);
            _lastGeminiFailureReason = reason;
        }
        else
        {
            Interlocked.Exchange(ref _groqBlockedUntilTicks, until);
            _lastGroqFailureReason = reason;
        }
    }

    private void MarkHealthy(ILlmProvider provider)
    {
        if (ReferenceEquals(provider, _gemini))
        {
            Interlocked.Exchange(ref _geminiBlockedUntilTicks, 0);
            _lastGeminiFailureReason = null;
        }
        else
        {
            Interlocked.Exchange(ref _groqBlockedUntilTicks, 0);
            _lastGroqFailureReason = null;
        }
    }

    public bool IsGeminiInCooldown => Interlocked.Read(ref _geminiBlockedUntilTicks) > DateTimeOffset.UtcNow.UtcTicks;
    public bool IsGroqInCooldown => Interlocked.Read(ref _groqBlockedUntilTicks) > DateTimeOffset.UtcNow.UtcTicks;

    private static T ParseJsonWithRepair<T>(string rawJson, string providerName)
    {
        var cleaned = StripMarkdownFences(rawJson);
        try
        {
            var data = JsonSerializer.Deserialize<T>(cleaned, JsonOpts);
            if (data is null)
                throw new LlmCallException(providerName, LlmFailureKind.InvalidOutput, "Deserialized JSON was null.");
            return data;
        }
        catch (JsonException ex)
        {
            var firstBrace = cleaned.IndexOf('{');
            var lastBrace = cleaned.LastIndexOf('}');
            if (firstBrace >= 0 && lastBrace > firstBrace)
            {
                var sliced = cleaned[firstBrace..(lastBrace + 1)];
                try
                {
                    var repaired = JsonSerializer.Deserialize<T>(sliced, JsonOpts);
                    if (repaired is not null) return repaired;
                }
                catch (JsonException)
                {
                }
            }
            throw new LlmCallException(providerName, LlmFailureKind.InvalidOutput, "Model produced invalid JSON.", ex);
        }
    }

    private static string StripMarkdownFences(string raw)
    {
        var s = raw.Trim();
        if (s.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
            s = s[7..].TrimStart();
        else if (s.StartsWith("```", StringComparison.Ordinal))
            s = s[3..].TrimStart();

        if (s.EndsWith("```", StringComparison.Ordinal))
            s = s[..^3].TrimEnd();

        return s;
    }

    private RequestGuard AcquireRequestGuard(string? requestId)
    {
        if (string.IsNullOrWhiteSpace(requestId))
            return new RequestGuard(null, _inFlightRequests);

        if (!_inFlightRequests.TryAdd(requestId, DateTimeOffset.UtcNow))
            throw new InvalidOperationException($"Duplicate concurrent AI request detected for requestId '{requestId}'.");

        return new RequestGuard(requestId, _inFlightRequests);
    }

    private sealed class RequestGuard : IDisposable
    {
        private readonly string? _id;
        private readonly ConcurrentDictionary<string, DateTimeOffset> _map;

        public RequestGuard(string? id, ConcurrentDictionary<string, DateTimeOffset> map)
        {
            _id = id;
            _map = map;
        }

        public void Dispose()
        {
            if (_id is not null)
                _map.TryRemove(_id, out _);
        }
    }
}
