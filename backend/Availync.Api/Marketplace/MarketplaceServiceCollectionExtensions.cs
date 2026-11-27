using Availync.Data;
using Availync.Data.Marketplace;
using Availync.Data.Reviews;
using Microsoft.AspNetCore.Authorization;

namespace Availync.Api.Marketplace;

public static class MarketplaceServiceCollectionExtensions
{
    public static IServiceCollection AddMarketplaceServices(
        this IServiceCollection services)
    {
        // The authentication module registers ICurrentUser.
        // Do not register a second implementation here.

        // Register the SQL connection factory abstraction.
        services.AddSingleton<ISqlConnectionFactory>(sp =>
        {
            var existing = sp.GetService<SqlConnectionFactory>();

            if (existing != null)
            {
                return existing;
            }

            var configuration =
                sp.GetRequiredService<IConfiguration>();

            var connectionString =
                configuration.GetConnectionString("DefaultConnection")
                ?? configuration.GetConnectionString("TestDatabase")
                ?? throw new InvalidOperationException(
                    "No database connection string configured for Marketplace.");

            return new SqlConnectionFactory(connectionString);
        });

        services.AddScoped<
            IMarketplaceRepository,
            MarketplaceRepository>();

        services.AddScoped<
            IReviewsRepository,
            ReviewsRepository>();

        // AddAvailyncAuth registers the real policy afterwards.
        services.AddAuthorization(options =>
        {
            if (options.GetPolicy("VerifiedActiveUser") == null)
            {
                options.AddPolicy(
                    "VerifiedActiveUser",
                    policy => policy.RequireAuthenticatedUser());
            }
        });

        return services;
    }
}