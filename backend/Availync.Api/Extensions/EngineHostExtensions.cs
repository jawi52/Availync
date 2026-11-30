using Availync.Api.Search;
using Availync.Api.Services;
using Availync.Core.Contracts;
using Availync.Data.Catalogue;
using Availync.Data.Loading;
using Availync.Engine.Availability;
using Availync.Engine.Ranking;
using Availync.Engine.Search;

namespace Availync.Api.Extensions;

public static class EngineHostExtensions
{
    public static IServiceCollection AddAvailyncEngineHost(
        this IServiceCollection services)
    {
        services.AddSingleton<ICatalogueNameRepository, CatalogueNameRepository>();
        services.AddSingleton<IProviderLoader, ProviderLoader>();
        services.AddSingleton<IAvailabilityChecker, AvailabilityChecker>();
        services.AddSingleton<IRankingEngine, RankingEngine>();
        services.AddSingleton<SearchPipeline>();
        services.AddSingleton<EngineHost>();

        services.AddSingleton<IProviderIndexRefresher>(
            sp => sp.GetRequiredService<EngineHost>());

        services.AddHostedService(
            sp => sp.GetRequiredService<EngineHost>());

        return services;
    }
}
