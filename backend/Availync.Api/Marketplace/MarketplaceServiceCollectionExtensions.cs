using Availync.Api.Services;
using Availync.Data;
using Availync.Data.Locations;
using Availync.Data.Marketplace;
using Availync.Data.Messaging;
using Availync.Data.Notifications;
using Availync.Data.Reviews;
using Microsoft.AspNetCore.Authorization;

namespace Availync.Api.Marketplace;

public static class MarketplaceServiceCollectionExtensions
{
    public static IServiceCollection AddMarketplaceServices(
        this IServiceCollection services)
    {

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
            INotificationRepository,
            NotificationRepository>();

        services.AddScoped<
            IMessagingRepository,
            MessagingRepository>();

        services.AddSingleton<
            IMessageRateLimiter,
            SlidingWindowMessageRateLimiter>();

        services.AddScoped<
            IAdminAnnouncementRepository,
            AdminAnnouncementRepository>();

        services.AddScoped<
            ILocationRepository,
            LocationRepository>();

        services.AddHttpClient<IRoutingService, OsrmRoutingService>();

        services.AddHostedService<NotificationOutboxWorker>();

        services.AddScoped<
            IMarketplaceRepository,
            MarketplaceRepository>();

        services.AddScoped<
            IReviewsRepository,
            ReviewsRepository>();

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
