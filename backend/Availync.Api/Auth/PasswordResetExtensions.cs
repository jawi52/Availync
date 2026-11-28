using System.Threading.RateLimiting;
using Availync.Api.Auth;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Availync.Api.Extensions;

public static class PasswordResetExtensions
{
    public const string PasswordResetRateLimitPolicy = "PasswordResetEndpoints";

    public static FixedWindowRateLimiterOptions CreatePasswordResetLimiterOptions() =>
        new()
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(15),
            QueueLimit = 0,
            AutoReplenishment = true
        };

    public static IServiceCollection AddAvailyncPasswordReset(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.Configure<EmailOptions>(
            configuration.GetSection(EmailOptions.SectionName));

        // Identity's built-in Data Protection token provider validates expiry,
        // purpose, user identity and the current security stamp.
        services.Configure<Microsoft.AspNetCore.Identity.DataProtectionTokenProviderOptions>(
            options => options.TokenLifespan = TimeSpan.FromHours(1));

        services.AddScoped<PasswordResetService>();

        services.Configure<RateLimiterOptions>(options =>
        {
            options.AddPolicy(PasswordResetRateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => CreatePasswordResetLimiterOptions()));
        });

        string provider = configuration["Email:Provider"]?.Trim() ?? "Console";

        if (string.Equals(provider, "Smtp", StringComparison.OrdinalIgnoreCase))
        {
            services.AddTransient<SmtpAuthEmailSender>();
            services.Replace(ServiceDescriptor.Transient<IEmailSender>(
                sp => sp.GetRequiredService<SmtpAuthEmailSender>()));
            services.AddTransient<IPasswordResetEmailSender>(
                sp => sp.GetRequiredService<SmtpAuthEmailSender>());
        }
        else if (string.Equals(provider, "Console", StringComparison.OrdinalIgnoreCase))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    "Email:Provider=Console is development-only. Configure SMTP for non-development environments.");
            }

            services.AddSingleton<ConsoleAuthEmailSender>();
            services.Replace(ServiceDescriptor.Singleton<IEmailSender>(
                sp => sp.GetRequiredService<ConsoleAuthEmailSender>()));
            services.AddSingleton<IPasswordResetEmailSender>(
                sp => sp.GetRequiredService<ConsoleAuthEmailSender>());
        }
        else
        {
            throw new InvalidOperationException(
                "Email:Provider must be either Console or Smtp.");
        }

        return services;
    }
}
