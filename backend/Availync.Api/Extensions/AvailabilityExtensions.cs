using Availync.Api.Services;
using Availync.Data.Availability;
using Availync.Engine.Availability;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Availync.Api.Extensions;

public static class AvailabilityExtensions
{
    public static IServiceCollection AddAvailyncAvailability(this IServiceCollection services)
    {
        services.AddScoped<IAvailabilityRepository, AvailabilityRepository>();
        services.AddScoped<AvailabilityChecker>();
        // Keep the existing index refresher registration if another module has supplied the real one.
        services.TryAddScoped<IProviderIndexRefresher, NoOpProviderIndexRefresher>();
        return services;
    }
}
