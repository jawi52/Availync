using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Availync.Api.AI;

public sealed class GeminiLlmProvider : ILlmProvider
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptionsMonitor<AiOptions> _options;
    private readonly ILogger<GeminiLlmProvider> _logger;

    public GeminiLlmProvider(
        IHttpClientFactory httpClientFactory,
        IOptionsMonitor<AiOptions> options,
        ILogger<GeminiLlmProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options;
        _logger = logger;
    }

    public string ProviderName => "Gemini";
    public string ModelName => _options.CurrentValue.Gemini.Model;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.CurrentValue.Gemini.ApiKey);

    public async Task<LlmChatResponse> CompleteChatAsync(LlmChatRequest request, CancellationToken ct = default)
    {
        var cfg = _options.CurrentValue.Gemini;
        if (string.IsNullOrWhiteSpace(cfg.ApiKey))
            throw new LlmCallException(ProviderName, LlmFailureKind.NotConfigured, "Gemini API key is not configured.");

        var contents = request.Messages.Select(m => new
        {
            role = m.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase) ? "model" : "user",
            parts = new[] { new { text = m.Content } }
        }).ToArray();

        var payload = new Dictionary<string, object?>
        {
            ["systemInstruction"] = new { parts = new[] { new { text = request.SystemPrompt } } },
            ["contents"] = contents,
            ["generationConfig"] = new
            {
                temperature = request.Temperature ?? cfg.Temperature,
                maxOutputTokens = request.MaxOutputTokens ?? cfg.MaxOutputTokens
            }
        };

        var (text, inTokens, outTokens) = await SendGenerateContentAsync(cfg, payload, ct);
        return new LlmChatResponse(text, ProviderName, cfg.Model, InputTokens: inTokens, OutputTokens: outTokens);
    }

    public async Task<LlmJsonResult> CompleteJsonAsync(LlmStructuredRequest request, CancellationToken ct = default)
    {
        var cfg = _options.CurrentValue.Gemini;
        if (string.IsNullOrWhiteSpace(cfg.ApiKey))
            throw new LlmCallException(ProviderName, LlmFailureKind.NotConfigured, "Gemini API key is not configured.");

        var generationConfig = new Dictionary<string, object?>
        {
            ["temperature"] = request.Temperature ?? 0.1,
            ["maxOutputTokens"] = request.MaxOutputTokens ?? cfg.MaxOutputTokens,
            ["responseMimeType"] = "application/json"
        };

        if (request.JsonSchema is { ValueKind: JsonValueKind.Object } schema)
        {
            generationConfig["responseSchema"] = schema;
        }

        var payload = new Dictionary<string, object?>
        {
            ["systemInstruction"] = new { parts = new[] { new { text = request.SystemPrompt } } },
            ["contents"] = new[]
            {
                new { role = "user", parts = new[] { new { text = request.UserPrompt } } }
            },
            ["generationConfig"] = generationConfig
        };

        var (text, inTokens, outTokens) = await SendGenerateContentAsync(cfg, payload, ct);
        return new LlmJsonResult(text, inTokens, outTokens);
    }

    public async Task<LlmProviderHealth> CheckHealthAsync(CancellationToken ct = default)
    {
        var cfg = _options.CurrentValue.Gemini;
        if (string.IsNullOrWhiteSpace(cfg.ApiKey))
        {
            return new LlmProviderHealth(
                ProviderName,
                Configured: false,
                Available: false,
                Model: cfg.Model,
                StatusMessage: "Gemini API key is not configured.");
        }

        try
        {
            var client = _httpClientFactory.CreateClient(nameof(GeminiLlmProvider));
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Min(cfg.TimeoutSeconds, 8)));

            var url = $"{cfg.BaseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(cfg.Model)}";
            using var msg = new HttpRequestMessage(HttpMethod.Get, url);
            msg.Headers.TryAddWithoutValidation("x-goog-api-key", cfg.ApiKey.Trim());

            using var resp = await client.SendAsync(msg, timeoutCts.Token);
            if (resp.IsSuccessStatusCode)
            {
                return new LlmProviderHealth(ProviderName, true, true, cfg.Model, "Gemini API is reachable.");
            }

            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest)
            {
                return new LlmProviderHealth(ProviderName, true, false, cfg.Model,
                    $"Gemini rejected credentials or model configuration (HTTP {(int)resp.StatusCode}).");
            }

            return new LlmProviderHealth(ProviderName, true, false, cfg.Model,
                $"Gemini returned HTTP {(int)resp.StatusCode}.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new LlmProviderHealth(ProviderName, true, false, cfg.Model, "Gemini health check timed out.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Gemini health check failed.");
            return new LlmProviderHealth(ProviderName, true, false, cfg.Model, "Gemini endpoint is unreachable.");
        }
    }

    private async Task<(string Text, int InputTokens, int OutputTokens)> SendGenerateContentAsync(
        GeminiOptions cfg,
        Dictionary<string, object?> payload,
        CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient(nameof(GeminiLlmProvider));
        var url = $"{cfg.BaseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(cfg.Model)}:generateContent";
        var jsonBody = JsonSerializer.Serialize(payload, JsonOpts);
        var maxRetries = Math.Clamp(_options.CurrentValue.MaxRetries, 0, 2);

        for (var attempt = 0; attempt <= maxRetries; attempt++)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(cfg.TimeoutSeconds, 5, 60)));

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
                };
                req.Headers.TryAddWithoutValidation("x-goog-api-key", cfg.ApiKey!.Trim());

                using var resp = await client.SendAsync(req, timeoutCts.Token);
                var respBody = await resp.Content.ReadAsStringAsync(timeoutCts.Token);

                if (resp.IsSuccessStatusCode)
                {
                    return ExtractTextFromGeminiResponse(respBody);
                }

                if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest)
                {
                    _logger.LogWarning("Gemini non-retryable error HTTP {StatusCode}.", (int)resp.StatusCode);
                    throw new LlmCallException(
                        ProviderName,
                        LlmFailureKind.InvalidConfiguration,
                        $"Gemini authentication or request configuration failed (HTTP {(int)resp.StatusCode}).");
                }

                if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    if (attempt < maxRetries)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(350 * (attempt + 1)), ct);
                        continue;
                    }
                    throw new LlmCallException(ProviderName, LlmFailureKind.RateLimited, "Gemini rate limit or quota exceeded.");
                }

                if ((int)resp.StatusCode >= 500)
                {
                    if (attempt < maxRetries)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(350 * (attempt + 1)), ct);
                        continue;
                    }
                    throw new LlmCallException(ProviderName, LlmFailureKind.TransientError, $"Gemini service error (HTTP {(int)resp.StatusCode}).");
                }

                throw new LlmCallException(ProviderName, LlmFailureKind.TransientError, $"Gemini unexpected HTTP {(int)resp.StatusCode}.");
            }
            catch (LlmCallException)
            {
                throw;
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                if (attempt < maxRetries) continue;
                throw new LlmCallException(ProviderName, LlmFailureKind.Timeout, "Gemini request timed out.", ex);
            }
            catch (HttpRequestException ex)
            {
                if (attempt < maxRetries)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * (attempt + 1)), ct);
                    continue;
                }
                throw new LlmCallException(ProviderName, LlmFailureKind.Unreachable, "Gemini API is unreachable.", ex);
            }
        }

        throw new LlmCallException(ProviderName, LlmFailureKind.TransientError, "Gemini request exhausted retries.");
    }

    private (string Text, int InputTokens, int OutputTokens) ExtractTextFromGeminiResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        int inTokens = 0;
        int outTokens = 0;
        if (doc.RootElement.TryGetProperty("usageMetadata", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            if (usage.TryGetProperty("promptTokenCount", out var p) && p.TryGetInt32(out var pv))
                inTokens = pv;
            if (usage.TryGetProperty("candidatesTokenCount", out var c) && c.TryGetInt32(out var cv))
                outTokens = cv;
        }

        if (!doc.RootElement.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0)
        {
            throw new LlmCallException(ProviderName, LlmFailureKind.InvalidOutput, "Gemini returned no candidates.");
        }

        var first = candidates[0];
        if (!first.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("parts", out var parts) ||
            parts.ValueKind != JsonValueKind.Array ||
            parts.GetArrayLength() == 0)
        {
            throw new LlmCallException(ProviderName, LlmFailureKind.InvalidOutput, "Gemini candidate contained no parts.");
        }

        var sb = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
            {
                sb.Append(textEl.GetString());
            }
        }

        var result = sb.ToString().Trim();
        if (string.IsNullOrWhiteSpace(result))
            throw new LlmCallException(ProviderName, LlmFailureKind.InvalidOutput, "Gemini returned empty text.");

        return (result, inTokens, outTokens);
    }
}
