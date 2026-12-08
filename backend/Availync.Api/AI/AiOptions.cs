namespace Availync.Api.AI;

public sealed class AiOptions
{
    public const string SectionName = "AI";

    public string PreferredProvider { get; set; } = "Gemini";
    public int MaxRetries { get; set; } = 1;
    public int CircuitBreakerSeconds { get; set; } = 60;
    public GeminiOptions Gemini { get; set; } = new();
    public OllamaOptions Ollama { get; set; } = new();
}

public sealed class GeminiOptions
{
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "gemini-2.5-flash";
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
    public int TimeoutSeconds { get; set; } = 20;
    public double Temperature { get; set; } = 0.2;
    public int MaxOutputTokens { get; set; } = 1024;
}

public sealed class OllamaOptions
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "qwen2.5:1.5b";
    public int TimeoutSeconds { get; set; } = 30;
    public double Temperature { get; set; } = 0.2;
    public int MaxOutputTokens { get; set; } = 768;
}
