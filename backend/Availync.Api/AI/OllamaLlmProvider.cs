using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Availync.Api.AI;

public sealed class OllamaLlmProvider : ILlmProvider
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptionsMonitor<AiOptions> _options;
    private readonly ILogger<OllamaLlmProvider> _logger;

    public OllamaLlmProvider(
        IHttpClientFactory httpClientFactory,
        IOptionsMonitor<AiOptions> options,
        ILogger<OllamaLlmProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options;
        _logger = logger;
    }

    public string ProviderName => "Ollama";
    public string ModelName => _options.CurrentValue.Ollama.Model;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.CurrentValue.Ollama.BaseUrl)
                             && !string.IsNullOrWhiteSpace(_options.CurrentValue.Ollama.Model);

    public async Task<LlmChatResponse> CompleteChatAsync(LlmChatRequest request, CancellationToken ct = default)
    {
        var cfg = _options.CurrentValue.Ollama;
        EnsureConfigured(cfg);

        var messages = new List<object>
        {
            new { role = "system", content = request.SystemPrompt }
        };

        foreach (var msg in request.Messages)
        {
            var role = msg.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
            messages.Add(new { role, content = msg.Content });
        }

        var payload = new Dictionary<string, object?>
        {
            ["model"] = cfg.Model,
            ["messages"] = messages,
            ["stream"] = false,
            ["options"] = new
            {
                temperature = request.Temperature ?? cfg.Temperature,
                num_predict = request.MaxOutputTokens ?? cfg.MaxOutputTokens
            }
        };

        var text = await SendChatAsync(cfg, payload, ct);
        return new LlmChatResponse(text, ProviderName, cfg.Model);
    }

    public async Task<string> CompleteJsonAsync(LlmStructuredRequest request, CancellationToken ct = default)
    {
        var cfg = _options.CurrentValue.Ollama;
        EnsureConfigured(cfg);

        var payload = new Dictionary<string, object?>
        {
            ["model"] = cfg.Model,
            ["messages"] = new object[]
            {
                new { role = "system", content = request.SystemPrompt },
                new { role = "user", content = request.UserPrompt }
            },
            ["format"] = "json",
            ["stream"] = false,
            ["options"] = new
            {
                temperature = request.Temperature ?? 0.1,
                num_predict = request.MaxOutputTokens ?? cfg.MaxOutputTokens
            }
        };

        return await SendChatAsync(cfg, payload, ct);
    }

    public async Task<LlmProviderHealth> CheckHealthAsync(CancellationToken ct = default)
    {
        var cfg = _options.CurrentValue.Ollama;
        if (!IsConfigured)
        {
            return new LlmProviderHealth(ProviderName, false, false, cfg.Model, "Ollama endpoint or model not configured.");
        }

        try
        {
            var client = _httpClientFactory.CreateClient(nameof(OllamaLlmProvider));
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

            var url = $"{cfg.BaseUrl.TrimEnd('/')}/api/tags";
            using var resp = await client.GetAsync(url, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                return new LlmProviderHealth(ProviderName, true, false, cfg.Model,
                    $"Ollama service returned HTTP {(int)resp.StatusCode}.");
            }

            var body = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            using var doc = JsonDocument.Parse(body);
            var hasModel = false;
            if (doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in models.EnumerateArray())
                {
                    if (m.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                    {
                        var name = nameEl.GetString() ?? "";
                        if (name.Equals(cfg.Model, StringComparison.OrdinalIgnoreCase) ||
                            name.StartsWith(cfg.Model + ":", StringComparison.OrdinalIgnoreCase))
                        {
                            hasModel = true;
                            break;
                        }
                    }
                }
            }

            return hasModel
                ? new LlmProviderHealth(ProviderName, true, true, cfg.Model, $"Ollama is running with model '{cfg.Model}'.")
                : new LlmProviderHealth(ProviderName, true, false, cfg.Model,
                    $"Ollama is running, but model '{cfg.Model}' is not pulled yet.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new LlmProviderHealth(ProviderName, true, false, cfg.Model, "Ollama health check timed out.");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Ollama health check failed.");
            return new LlmProviderHealth(ProviderName, true, false, cfg.Model, "Ollama local service is not reachable.");
        }
    }

    private void EnsureConfigured(OllamaOptions cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.BaseUrl) || string.IsNullOrWhiteSpace(cfg.Model))
            throw new LlmCallException(ProviderName, LlmFailureKind.NotConfigured, "Ollama endpoint or model is not configured.");
    }

    private async Task<string> SendChatAsync(
        OllamaOptions cfg,
        Dictionary<string, object?> payload,
        CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient(nameof(OllamaLlmProvider));
        var url = $"{cfg.BaseUrl.TrimEnd('/')}/api/chat";
        var jsonBody = JsonSerializer.Serialize(payload, JsonOpts);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(cfg.TimeoutSeconds, 5, 120)));

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
            };
            using var resp = await client.SendAsync(req, timeoutCts.Token);
            var respBody = await resp.Content.ReadAsStringAsync(timeoutCts.Token);

            if (!resp.IsSuccessStatusCode)
            {
                throw new LlmCallException(
                    ProviderName,
                    LlmFailureKind.TransientError,
                    $"Ollama returned HTTP {(int)resp.StatusCode}.");
            }

            using var doc = JsonDocument.Parse(respBody);
            if (!doc.RootElement.TryGetProperty("message", out var message) ||
                !message.TryGetProperty("content", out var contentEl) ||
                contentEl.ValueKind != JsonValueKind.String)
            {
                throw new LlmCallException(ProviderName, LlmFailureKind.InvalidOutput, "Ollama response missing message content.");
            }

            var text = contentEl.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(text))
                throw new LlmCallException(ProviderName, LlmFailureKind.InvalidOutput, "Ollama returned empty text.");

            return text;
        }
        catch (LlmCallException)
        {
            throw;
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new LlmCallException(ProviderName, LlmFailureKind.Timeout, "Ollama request timed out.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new LlmCallException(ProviderName, LlmFailureKind.Unreachable, "Ollama local service is unreachable.", ex);
        }
        catch (JsonException ex)
        {
            throw new LlmCallException(ProviderName, LlmFailureKind.InvalidOutput, "Ollama returned malformed JSON.", ex);
        }
    }
}
