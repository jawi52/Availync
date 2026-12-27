using System.Threading.RateLimiting;
using Availync.Api.Auth;
using Availync.Api.Email;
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
        services.Configure<OtpOptions>(
            configuration.GetSection(OtpOptions.SectionName));

        services.Configure<Microsoft.AspNetCore.Identity.DataProtectionTokenProviderOptions>(
            options => options.TokenLifespan = TimeSpan.FromHours(1));

        services.AddSingleton<OtpService>();
        var otpStoreMode = configuration["Otp:StoreMode"]?.Trim();
        if (string.Equals(otpStoreMode, "SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            if (environment.IsProduction())
            {
                var pepper = configuration["Otp:Pepper"];
                if (string.IsNullOrWhiteSpace(pepper) || pepper.Length < 32)
                    throw new InvalidOperationException("Production SQL OTP storage requires Otp:Pepper with at least 32 characters.");
            }
            services.AddSingleton<SqlOtpStore>();
            services.AddSingleton<IOtpStore>(sp => sp.GetRequiredService<SqlOtpStore>());
            services.AddHostedService<OtpCleanupHostedService>();
        }
        else
        {
            services.AddSingleton<IOtpStore>(sp => new InMemoryOtpStore(sp.GetRequiredService<OtpService>()));
        }
        services.AddScoped<PasswordResetService>();
        services.AddSingleton<BackgroundEmailQueue>();
        services.AddSingleton<IBackgroundEmailQueue>(sp => sp.GetRequiredService<BackgroundEmailQueue>());
        services.AddHostedService<BackgroundEmailHostedService>();

        services.Configure<RateLimiterOptions>(options =>
        {
            options.AddPolicy(PasswordResetRateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => CreatePasswordResetLimiterOptions()));
        });

        string provider = configuration["Email:Provider"]?.Trim()
            ?? (environment.IsDevelopment() ? "Console" : "Disabled");

        if (string.Equals(provider, "Smtp", StringComparison.OrdinalIgnoreCase))
        {
            var bound = configuration.GetSection(EmailOptions.SectionName).Get<EmailOptions>() ?? new EmailOptions();
            SmtpAuthEmailSender.ValidateSmtpOptions(bound);

            services.AddTransient<SmtpAuthEmailSender>();
            services.Replace(ServiceDescriptor.Transient<IEmailSender>(
                sp => sp.GetRequiredService<SmtpAuthEmailSender>()));
            services.AddTransient<IPasswordResetEmailSender>(
                sp => sp.GetRequiredService<SmtpAuthEmailSender>());
            services.AddTransient<IAvailyncEmailService>(
                sp => sp.GetRequiredService<SmtpAuthEmailSender>());
        }
        else if (string.Equals(provider, "Console", StringComparison.OrdinalIgnoreCase))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    "Email:Provider=Console is development-only. Configure Smtp or Disabled for non-development environments.");
            }

            services.AddSingleton<ConsoleAuthEmailSender>();
            services.Replace(ServiceDescriptor.Singleton<IEmailSender>(
                sp => sp.GetRequiredService<ConsoleAuthEmailSender>()));
            services.AddSingleton<IPasswordResetEmailSender>(
                sp => sp.GetRequiredService<ConsoleAuthEmailSender>());
            services.AddSingleton<IAvailyncEmailService>(
                sp => sp.GetRequiredService<ConsoleAuthEmailSender>());
        }
        else if (string.Equals(provider, "Disabled", StringComparison.OrdinalIgnoreCase))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    "Email:Provider=Disabled is not allowed outside development. Configure Email:Provider=Smtp for production.");
            }

            services.AddSingleton<DisabledAuthEmailSender>();
            services.Replace(ServiceDescriptor.Singleton<IEmailSender>(
                sp => sp.GetRequiredService<DisabledAuthEmailSender>()));
            services.AddSingleton<IPasswordResetEmailSender>(
                sp => sp.GetRequiredService<DisabledAuthEmailSender>());
            services.AddSingleton<IAvailyncEmailService>(
                sp => sp.GetRequiredService<DisabledAuthEmailSender>());
        }
        else
        {
            throw new InvalidOperationException(
                "Email:Provider must be Console, Smtp, or Disabled.");
        }

        return services;
    }
}

// Registers OTP storage, periodic cleanup, password-reset services, rate limiting, and configured transactional email senders.
