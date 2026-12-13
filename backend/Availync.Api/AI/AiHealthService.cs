namespace Availync.Api.AI;

public sealed record AiSystemHealthReport(
    string ActiveProvider,
    string PreferredProvider,
    bool AutoFallbackEnabled,
    bool FallbackAvailable,
    bool GeminiInCooldown,
    bool GroqInCooldown,
    LlmProviderHealth Gemini,
    LlmProviderHealth Groq);

public sealed record PublicAiHealthReport(
    bool Available,
    string ActiveProvider,
    bool FallbackAvailable);

public sealed class AiHealthService
{
    private readonly GeminiLlmProvider _gemini;
    private readonly GroqLlmProvider _groq;
    private readonly LlmProviderResolver _resolver;

    public AiHealthService(
        GeminiLlmProvider gemini,
        GroqLlmProvider groq,
        LlmProviderResolver resolver)
    {
        _gemini = gemini;
        _groq = groq;
        _resolver = resolver;
    }

    public async Task<AiSystemHealthReport> GetStatusAsync(CancellationToken ct = default)
    {
        var geminiTask = _gemini.CheckHealthAsync(ct);
        var groqTask = _groq.CheckHealthAsync(ct);
        await Task.WhenAll(geminiTask, groqTask);

        var gemini = geminiTask.Result;
        var groq = groqTask.Result;

        var preferGroq = _resolver.EffectivePreferredProvider.Equals("Groq", StringComparison.OrdinalIgnoreCase);
        var primary = preferGroq ? groq : gemini;
        var secondary = preferGroq ? gemini : groq;
        bool primaryInCooldown = preferGroq ? _resolver.IsGroqInCooldown : _resolver.IsGeminiInCooldown;
        bool secondaryInCooldown = preferGroq ? _resolver.IsGeminiInCooldown : _resolver.IsGroqInCooldown;

        var active = primary.Available && !primaryInCooldown
            ? primary.ProviderName
            : _resolver.EffectiveAutoFallbackEnabled && secondary.Available && !secondaryInCooldown
                ? secondary.ProviderName
                : "Unavailable";

        return new AiSystemHealthReport(
            ActiveProvider: active,
            PreferredProvider: _resolver.EffectivePreferredProvider,
            AutoFallbackEnabled: _resolver.EffectiveAutoFallbackEnabled,
            FallbackAvailable: secondary.Available && _resolver.EffectiveAutoFallbackEnabled,
            GeminiInCooldown: _resolver.IsGeminiInCooldown,
            GroqInCooldown: _resolver.IsGroqInCooldown,
            Gemini: gemini,
            Groq: groq);
    }

    public async Task<PublicAiHealthReport> GetPublicStatusAsync(CancellationToken ct = default)
    {
        var full = await GetStatusAsync(ct);
        return new PublicAiHealthReport(
            Available: !string.Equals(full.ActiveProvider, "Unavailable", StringComparison.OrdinalIgnoreCase),
            ActiveProvider: full.ActiveProvider,
            FallbackAvailable: full.FallbackAvailable);
    }
}
