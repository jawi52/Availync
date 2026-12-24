using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Availync.Api.AI;

/// <summary>
/// Groq Cloud API provider using the OpenAI-compatible Chat Completions endpoint (POST /openai/v1/chat/completions).
/// </summary>
public sealed class GroqLlmProvider : ILlmProvider
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptionsMonitor<AiOptions> _options;
    private readonly ILogger<GroqLlmProvider> _logger;

    public GroqLlmProvider(
        IHttpClientFactory httpClientFactory,
        IOptionsMonitor<AiOptions> options,
        ILogger<GroqLlmProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options;
        _logger = logger;
    }

    public string ProviderName => "Groq";
    public string ModelName => _options.CurrentValue.Groq.Model;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.CurrentValue.Groq.ApiKey);

    public async Task<LlmChatResponse> CompleteChatAsync(LlmChatRequest request, CancellationToken ct = default)
    {
        var cfg = _options.CurrentValue.Groq;
        EnsureConfigured(cfg);

        var messages = new List<object>
        {
            new { role = "system", content = request.SystemPrompt }
        };
        foreach (var m in request.Messages)
        {
            messages.Add(new
            {
                role = m.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user",
                content = m.Content
            });
        }

        var payload = new Dictionary<string, object?>
        {
            ["model"] = cfg.Model,
            ["messages"] = messages,
            ["temperature"] = request.Temperature ?? cfg.Temperature,
            ["max_tokens"] = request.MaxOutputTokens ?? cfg.MaxOutputTokens
        };

        var (text, inTokens, outTokens) = await SendChatCompletionsAsync(cfg, payload, ct);
        return new LlmChatResponse(text, ProviderName, cfg.Model, InputTokens: inTokens, OutputTokens: outTokens);
    }

    public async Task<LlmJsonResult> CompleteJsonAsync(LlmStructuredRequest request, CancellationToken ct = default)
    {
        var cfg = _options.CurrentValue.Groq;
        EnsureConfigured(cfg);

        object responseFormat = request.JsonSchema is { ValueKind: JsonValueKind.Object } schema
            ? new
            {
                type = "json_schema",
                json_schema = new
                {
                    name = "availync_structured_response",
                    strict = false,
                    schema
                }
            }
            : new { type = "json_object" };

        var messages = new[]
        {
            new { role = "system", content = request.SystemPrompt + "\nReturn ONLY valid JSON with no markdown fences." },
            new { role = "user", content = request.UserPrompt }
        };

        var payload = new Dictionary<string, object?>
        {
            ["model"] = cfg.Model,
            ["messages"] = messages,
            ["response_format"] = responseFormat,
            ["temperature"] = request.Temperature ?? 0.1,
            ["max_tokens"] = request.MaxOutputTokens ?? cfg.MaxOutputTokens
        };

        try
        {
            var (text, inTokens, outTokens) = await SendChatCompletionsAsync(cfg, payload, ct);
            return new LlmJsonResult(text, inTokens, outTokens);
        }
        catch (LlmCallException ex) when (
            ex.Kind == LlmFailureKind.InvalidConfiguration &&
            request.JsonSchema.HasValue &&
            ex.Message.Contains("400", StringComparison.Ordinal))
        {
            // Fallback within structured call to standard json_object mode if a model rejects specific schema keywords
            payload["response_format"] = new { type = "json_object" };
            var (text, inTokens, outTokens) = await SendChatCompletionsAsync(cfg, payload, ct);
            return new LlmJsonResult(text, inTokens, outTokens);
        }
    }

    public async Task<LlmProviderHealth> CheckHealthAsync(CancellationToken ct = default)
    {
        var cfg = _options.CurrentValue.Groq;
        if (string.IsNullOrWhiteSpace(cfg.ApiKey))
        {
            return new LlmProviderHealth(
                ProviderName,
                Configured: false,
                Available: false,
                Model: cfg.Model,
                StatusMessage: "Groq API key is not configured.");
        }

        try
        {
            var client = _httpClientFactory.CreateClient(nameof(GroqLlmProvider));
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Min(cfg.TimeoutSeconds, 8)));

            var url = $"{cfg.BaseUrl.TrimEnd('/')}/models";
            using var msg = new HttpRequestMessage(HttpMethod.Get, url);
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey.Trim());

            using var resp = await client.SendAsync(msg, timeoutCts.Token);
            if (resp.IsSuccessStatusCode)
            {
                return new LlmProviderHealth(ProviderName, true, true, cfg.Model, "Groq Cloud API is reachable.");
            }

            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return new LlmProviderHealth(ProviderName, true, false, cfg.Model,
                    $"Groq Cloud rejected API credentials (HTTP {(int)resp.StatusCode}).");
            }

            return new LlmProviderHealth(ProviderName, true, false, cfg.Model,
                $"Groq Cloud API returned HTTP {(int)resp.StatusCode}.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new LlmProviderHealth(ProviderName, true, false, cfg.Model, "Groq Cloud health check timed out.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Groq health check failed.");
            return new LlmProviderHealth(ProviderName, true, false, cfg.Model, "Groq Cloud endpoint is unreachable.");
        }
    }

    private void EnsureConfigured(GroqOptions cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.ApiKey) || string.IsNullOrWhiteSpace(cfg.BaseUrl) || string.IsNullOrWhiteSpace(cfg.Model))
        {
            throw new LlmCallException(ProviderName, LlmFailureKind.NotConfigured, "Groq API key or endpoint is not configured.");
        }
    }

    private async Task<(string Text, int InputTokens, int OutputTokens)> SendChatCompletionsAsync(
        GroqOptions cfg,
        Dictionary<string, object?> payload,
        CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient(nameof(GroqLlmProvider));
        var url = $"{cfg.BaseUrl.TrimEnd('/')}/chat/completions";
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
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey!.Trim());

                using var resp = await client.SendAsync(req, timeoutCts.Token);
                var respBody = await resp.Content.ReadAsStringAsync(timeoutCts.Token);

                if (resp.IsSuccessStatusCode)
                {
                    return ExtractGroqResponse(respBody);
                }

                if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest)
                {
                    _logger.LogWarning("Groq non-retryable error HTTP {StatusCode}.", (int)resp.StatusCode);
                    throw new LlmCallException(
                        ProviderName,
                        LlmFailureKind.InvalidConfiguration,
                        $"Groq authentication or request configuration failed (HTTP {(int)resp.StatusCode}).");
                }

                if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    if (attempt < maxRetries)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(350 * (attempt + 1)), ct);
                        continue;
                    }
                    throw new LlmCallException(ProviderName, LlmFailureKind.RateLimited, "Groq rate limit or quota exceeded.");
                }

                if ((int)resp.StatusCode >= 500)
                {
                    if (attempt < maxRetries)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(350 * (attempt + 1)), ct);
                        continue;
                    }
                    throw new LlmCallException(ProviderName, LlmFailureKind.TransientError, $"Groq service error (HTTP {(int)resp.StatusCode}).");
                }

                throw new LlmCallException(ProviderName, LlmFailureKind.TransientError, $"Groq unexpected HTTP {(int)resp.StatusCode}.");
            }
            catch (LlmCallException)
            {
                throw;
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                if (attempt < maxRetries) continue;
                throw new LlmCallException(ProviderName, LlmFailureKind.Timeout, "Groq request timed out.", ex);
            }
            catch (HttpRequestException ex)
            {
                if (attempt < maxRetries)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * (attempt + 1)), ct);
                    continue;
                }
                throw new LlmCallException(ProviderName, LlmFailureKind.Unreachable, "Groq API is unreachable.", ex);
            }
            catch (JsonException ex)
            {
                throw new LlmCallException(ProviderName, LlmFailureKind.InvalidOutput, "Groq returned malformed JSON.", ex);
            }
        }

        throw new LlmCallException(ProviderName, LlmFailureKind.TransientError, "Groq request exhausted retries.");
    }

    private (string Text, int InputTokens, int OutputTokens) ExtractGroqResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        int inTokens = 0;
        int outTokens = 0;
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            if (usage.TryGetProperty("prompt_tokens", out var p) && p.TryGetInt32(out var pVal))
                inTokens = pVal;
            else if (usage.TryGetProperty("input_tokens", out var inp) && inp.TryGetInt32(out var iVal))
                inTokens = iVal;

            if (usage.TryGetProperty("completion_tokens", out var c) && c.TryGetInt32(out var cVal))
                outTokens = cVal;
            else if (usage.TryGetProperty("output_tokens", out var outp) && outp.TryGetInt32(out var oVal))
                outTokens = oVal;
        }

        if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
        {
            if (choices[0].TryGetProperty("message", out var msg) &&
                msg.TryGetProperty("content", out var content) &&
                content.ValueKind == JsonValueKind.String)
            {
                var text = content.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(text))
                    return (text, inTokens, outTokens);
            }
        }

        throw new LlmCallException(ProviderName, LlmFailureKind.InvalidOutput, "Groq response did not contain output text.");
    }
}
