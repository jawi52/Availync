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
    private readonly OllamaLlmProvider _ollama;
    private readonly IOptionsMonitor<AiOptions> _options;
    private readonly ILogger<LlmProviderResolver> _logger;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _inFlightRequests = new();
    private long _geminiBlockedUntilTicks;
    private string? _lastGeminiFailureReason;

    public LlmProviderResolver(
        GeminiLlmProvider gemini,
        OllamaLlmProvider ollama,
        IOptionsMonitor<AiOptions> options,
        ILogger<LlmProviderResolver> logger)
    {
        _gemini = gemini;
        _ollama = ollama;
        _options = options;
        _logger = logger;
    }

    public async Task<LlmChatResponse> CompleteChatAsync(LlmChatRequest request, CancellationToken ct = default)
    {
        using var guard = AcquireRequestGuard(request.RequestId);

        var (primary, fallback, skipReason) = SelectProviders();
        try
        {
            var response = await primary.CompleteChatAsync(request, ct);
            if (ReferenceEquals(primary, _gemini))
            {
                MarkGeminiHealthy();
            }
            return response with
            {
                FallbackUsed = !ReferenceEquals(primary, _gemini) && _gemini.IsConfigured,
                FallbackReason = skipReason
            };
        }
        catch (LlmCallException ex) when (ex.IsRecoverableForFallback && fallback is not null)
        {
            if (ReferenceEquals(primary, _gemini))
            {
                TripGeminiCircuit(ex.Message);
            }
            _logger.LogWarning("Primary LLM provider {Primary} failed ({Kind}): {Reason}. Falling back to {Fallback}.",
                primary.ProviderName, ex.Kind, ex.Message, fallback.ProviderName);

            var fbResponse = await fallback.CompleteChatAsync(request, ct);
            return fbResponse with
            {
                FallbackUsed = true,
                FallbackReason = ex.Message
            };
        }
    }

    public async Task<LlmStructuredResponse<T>> ExtractStructuredAsync<T>(
        LlmStructuredRequest request,
        CancellationToken ct = default)
    {
        using var guard = AcquireRequestGuard(request.RequestId);

        var (primary, fallback, skipReason) = SelectProviders();
        try
        {
            var rawJson = await primary.CompleteJsonAsync(request, ct);
            var parsed = ParseJsonWithRepair<T>(rawJson, primary.ProviderName);
            if (ReferenceEquals(primary, _gemini))
            {
                MarkGeminiHealthy();
            }
            return new LlmStructuredResponse<T>(
                parsed,
                rawJson,
                primary.ProviderName,
                primary.ModelName,
                FallbackUsed: !ReferenceEquals(primary, _gemini) && _gemini.IsConfigured,
                FallbackReason: skipReason);
        }
        catch (LlmCallException ex) when (ex.IsRecoverableForFallback && fallback is not null)
        {
            if (ReferenceEquals(primary, _gemini))
            {
                TripGeminiCircuit(ex.Message);
            }
            _logger.LogWarning("Primary LLM structured extraction {Primary} failed ({Kind}): {Reason}. Falling back to {Fallback}.",
                primary.ProviderName, ex.Kind, ex.Message, fallback.ProviderName);

            var rawJson = await fallback.CompleteJsonAsync(request, ct);
            var parsed = ParseJsonWithRepair<T>(rawJson, fallback.ProviderName);
            return new LlmStructuredResponse<T>(
                parsed,
                rawJson,
                fallback.ProviderName,
                fallback.ModelName,
                FallbackUsed: true,
                FallbackReason: ex.Message);
        }
    }

    private (ILlmProvider Primary, ILlmProvider? Fallback, string? SkipReason) SelectProviders()
    {
        var preferGemini = !_options.CurrentValue.PreferredProvider.Equals("Ollama", StringComparison.OrdinalIgnoreCase);

        if (!preferGemini)
        {
            return (_ollama, _gemini.IsConfigured ? _gemini : null, "Configured to prefer local Ollama.");
        }

        if (!_gemini.IsConfigured)
        {
            return (_ollama, null, "Gemini API key is not configured.");
        }

        var blockedUntilTicks = Interlocked.Read(ref _geminiBlockedUntilTicks);
        if (blockedUntilTicks > DateTimeOffset.UtcNow.UtcTicks)
        {
            return (_ollama, _gemini, _lastGeminiFailureReason ?? "Gemini temporarily cooling down after a failure.");
        }

        return (_gemini, _ollama, null);
    }

    private void TripGeminiCircuit(string reason)
    {
        var cooldown = Math.Clamp(_options.CurrentValue.CircuitBreakerSeconds, 10, 300);
        var until = DateTimeOffset.UtcNow.AddSeconds(cooldown).UtcTicks;
        Interlocked.Exchange(ref _geminiBlockedUntilTicks, until);
        _lastGeminiFailureReason = reason;
    }

    private void MarkGeminiHealthy()
    {
        Interlocked.Exchange(ref _geminiBlockedUntilTicks, 0);
        _lastGeminiFailureReason = null;
    }

    public bool IsGeminiInCooldown => Interlocked.Read(ref _geminiBlockedUntilTicks) > DateTimeOffset.UtcNow.UtcTicks;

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
            // Attempt minimal slice repair from first '{' to last '}'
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
                    // Fall through to throw LlmCallException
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
