using Availync.Api.Services;
using Availync.Data;
using Availync.Data.Catalogue;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Availync.Api.Extensions;

public static class CatalogueExtensions
{
    public static IServiceCollection AddAvailyncCatalogue(
        this IServiceCollection services)
    {
        services.TryAddSingleton<ISqlConnectionFactory>(
            serviceProvider =>
                serviceProvider.GetRequiredService<SqlConnectionFactory>());

        services.AddScoped<
            ICatalogueNameRepository,
            CatalogueNameRepository>();

        services.TryAddScoped<
            IProviderIndexRefresher,
            NoOpProviderIndexRefresher>();

        services.AddScoped<
            IProviderCatalogueRepository,
            ProviderCatalogueRepository>();

        services.AddScoped<
            IProviderListingRepository,
            ProviderListingRepository>();
        services.AddScoped<
            IProviderPortfolioRepository,
            ProviderPortfolioRepository>();
        services.AddScoped<
            IPublicProviderProfileRepository,
            PublicProviderProfileRepository>();

        return services;
    }
}