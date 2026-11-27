using Availync.Api.Services;
using Availync.Data.Catalogue;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Availync.Api.Extensions;

public static class CatalogueExtensions
{
    public static IServiceCollection AddAvailyncCatalogue(
        this IServiceCollection services)
    {
        services.AddScoped<
            ICatalogueNameRepository,
            CatalogueNameRepository>();

        services.TryAddScoped<
            IProviderIndexRefresher,
            NoOpProviderIndexRefresher>();

        return services;
    }
}