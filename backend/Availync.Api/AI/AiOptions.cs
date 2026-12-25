namespace Availync.Api.AI;

public sealed class AiOptions
{
    public const string SectionName = "AI";

    public string PreferredProvider { get; set; } = "Gemini";
    public bool AutoFallbackEnabled { get; set; } = true;
    public int MaxRetries { get; set; } = 1;
    public int CircuitBreakerSeconds { get; set; } = 60;
    public GeminiOptions Gemini { get; set; } = new();
    public GroqOptions Groq { get; set; } = new();
    public AiTokenLimitOptions Limits { get; set; } = new();
    public AiRateLimitOptions RateLimits { get; set; } = new();
    public AiBudgetOptions Budget { get; set; } = new();
    public AiUsageStoreOptions UsageStore { get; set; } = new();
}

public sealed class AiUsageStoreOptions
{
    public string Mode { get; set; } = "InMemory";
}

public sealed class GeminiOptions
{
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "gemini-3.1-flash-lite";
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
    public int TimeoutSeconds { get; set; } = 20;
    public double Temperature { get; set; } = 0.2;
    public int MaxOutputTokens { get; set; } = 1024;
    // Gemini 2.5 Flash standard paid tier reference pricing (USD per 1M tokens)
    public decimal? InputCostPer1MTokensUsd { get; set; } = 0.30m;
    public decimal? OutputCostPer1MTokensUsd { get; set; } = 2.50m;
}

public sealed class GroqOptions
{
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "openai/gpt-oss-120b";
    public string BaseUrl { get; set; } = "https://api.groq.com/openai/v1";
    public int TimeoutSeconds { get; set; } = 25;
    public double Temperature { get; set; } = 0.2;
    public int MaxOutputTokens { get; set; } = 1024;
    public decimal? InputCostPer1MTokensUsd { get; set; } = 0.15m;
    public decimal? OutputCostPer1MTokensUsd { get; set; } = 0.60m;
}

public sealed class AiTokenLimitOptions
{
    public int SearchMaxInputTokens { get; set; } = 400;
    public int SearchMaxOutputTokens { get; set; } = 384;
    public int ChatMaxInputTokens { get; set; } = 1600;
    public int ChatMaxOutputTokens { get; set; } = 768;
}

public sealed class AiRateLimitOptions
{
    public int UserPerMinute { get; set; } = 20;
    public int UserPerHour { get; set; } = 120;
    public int UserPerDay { get; set; } = 500;
    public int MaxConcurrentPerUser { get; set; } = 3;

    public int AnonymousPerMinute { get; set; } = 8;
    public int AnonymousPerHour { get; set; } = 40;
    public int AnonymousPerDay { get; set; } = 120;
    public int MaxConcurrentPerIp { get; set; } = 2;

    public int GlobalPerMinute { get; set; } = 120;
    public int GlobalPerDay { get; set; } = 5000;
    public int MaxConcurrentGlobal { get; set; } = 20;

    public int AbuseThresholdViolations { get; set; } = 3;
    public int AbuseCooldownSeconds { get; set; } = 120;
}

public sealed class AiBudgetOptions
{
    public long DailyTokenBudget { get; set; } = 2_000_000;
    public long MonthlyTokenBudget { get; set; } = 30_000_000;
    public decimal? DailySpendLimitUsd { get; set; } = 5.00m;
    public decimal? MonthlySpendLimitUsd { get; set; } = 50.00m;
    public int WarningThresholdPercent { get; set; } = 80;
    public bool HardStopOnBudgetExceeded { get; set; } = true;
}
