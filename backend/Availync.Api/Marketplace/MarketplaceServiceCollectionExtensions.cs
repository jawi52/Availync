using Availync.Api.Marketplace.Common;
using Availync.Data;
using Availync.Data.Marketplace;
using Microsoft.AspNetCore.Authorization;

namespace Availync.Api.Marketplace;

public static class MarketplaceServiceCollectionExtensions
{
    public static IServiceCollection AddMarketplaceServices(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();

        // Register ICurrentUser abstraction backed by HttpContext
        services.AddScoped<ICurrentUser, HttpCurrentUser>();

        // Ensure ISqlConnectionFactory is resolved from existing SqlConnectionFactory if not already mapped
        services.AddSingleton<ISqlConnectionFactory>(sp =>
        {
            var existing = sp.GetService<SqlConnectionFactory>();
            if (existing != null)
            {
                return existing;
            }

            var configuration = sp.GetRequiredService<IConfiguration>();
            var connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? configuration.GetConnectionString("TestDatabase")
                ?? throw new InvalidOperationException("No database connection string configured for Marketplace.");
            return new SqlConnectionFactory(connectionString);
        });

        // Register Dapper Marketplace Repository
        services.AddScoped<IMarketplaceRepository, MarketplaceRepository>();

        // Configure fallback VerifiedActiveUser policy to ensure controllers work cleanly before Tajamul merges A1 auth
        services.AddAuthorization(options =>
        {
            if (options.GetPolicy("VerifiedActiveUser") == null)
            {
                options.AddPolicy("VerifiedActiveUser", policy => policy.RequireAuthenticatedUser());
            }
        });

        return services;
    }
}
