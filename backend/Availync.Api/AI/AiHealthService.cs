namespace Availync.Api.AI;

public sealed record AiSystemHealthReport(
    string ActiveProvider,
    bool FallbackAvailable,
    bool GeminiInCooldown,
    LlmProviderHealth Gemini,
    LlmProviderHealth Ollama);

public sealed class AiHealthService
{
    private readonly GeminiLlmProvider _gemini;
    private readonly OllamaLlmProvider _ollama;
    private readonly LlmProviderResolver _resolver;

    public AiHealthService(
        GeminiLlmProvider gemini,
        OllamaLlmProvider ollama,
        LlmProviderResolver resolver)
    {
        _gemini = gemini;
        _ollama = ollama;
        _resolver = resolver;
    }

    public async Task<AiSystemHealthReport> GetStatusAsync(CancellationToken ct = default)
    {
        var geminiTask = _gemini.CheckHealthAsync(ct);
        var ollamaTask = _ollama.CheckHealthAsync(ct);
        await Task.WhenAll(geminiTask, ollamaTask);

        var gemini = geminiTask.Result;
        var ollama = ollamaTask.Result;

        var active = gemini.Available && !_resolver.IsGeminiInCooldown
            ? gemini.ProviderName
            : ollama.Available
                ? ollama.ProviderName
                : "Unavailable";

        return new AiSystemHealthReport(
            ActiveProvider: active,
            FallbackAvailable: ollama.Available,
            GeminiInCooldown: _resolver.IsGeminiInCooldown,
            Gemini: gemini,
            Ollama: ollama);
    }
}
