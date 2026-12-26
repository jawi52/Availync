using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Availync.Api.AI;

public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddAvailyncAi(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));

        services.AddHttpClient(nameof(GeminiLlmProvider));
        services.AddHttpClient(nameof(GroqLlmProvider));

        var storeMode = configuration["AI:UsageStore:Mode"]?.Trim();
        if (string.Equals(storeMode, "SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IAiUsageStore, SqlAiUsageStore>();
        }
        else
        {
            services.AddSingleton<IAiUsageStore, InMemoryAiUsageStore>();
        }
        services.AddSingleton<IAiUsageTracker, AiUsageTracker>();
        services.AddHostedService<AiUsageHydrationHostedService>();
        services.AddSingleton<IAiRateLimiter, SlidingWindowAiRateLimiter>();
        services.AddSingleton<GeminiLlmProvider>();
        services.AddSingleton<GroqLlmProvider>();
        services.AddSingleton<LlmProviderResolver>();
        services.TryAddSingleton<ILlmProviderResolver>(sp => sp.GetRequiredService<LlmProviderResolver>());
        services.AddSingleton<IAiRuntimeSettingsStore, SqlAiRuntimeSettingsStore>();
        services.AddHostedService<AiRuntimeSettingsHostedService>();
        services.AddSingleton<AiHealthService>();
        services.AddSingleton<AssistantConversationStore>();

        services.AddScoped<AvailyncSystemContextProvider>();
        services.AddScoped<INlpSearchService, NlpSearchService>();
        services.AddScoped<IAvailyncAssistantService, AvailyncAssistantService>();

        return services;
    }
}
