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
        services.AddHttpClient(nameof(OllamaLlmProvider));

        services.AddSingleton<GeminiLlmProvider>();
        services.AddSingleton<OllamaLlmProvider>();
        services.AddSingleton<LlmProviderResolver>();
        services.TryAddSingleton<ILlmProviderResolver>(sp => sp.GetRequiredService<LlmProviderResolver>());
        services.AddSingleton<AiHealthService>();
        services.AddSingleton<AssistantConversationStore>();

        services.AddScoped<AvailyncSystemContextProvider>();
        services.AddScoped<INlpSearchService, NlpSearchService>();
        services.AddScoped<IAvailyncAssistantService, AvailyncAssistantService>();

        return services;
    }
}
