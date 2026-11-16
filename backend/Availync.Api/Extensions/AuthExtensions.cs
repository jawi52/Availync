
using System.Threading.RateLimiting;
using Availync.Api.Auth;
using Availync.Data;
using Availync.Identity;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Availync.Api.Extensions;

public static class AuthExtensions
{
    public const string AuthRateLimitPolicy = "AuthEndpoints";

    public static IServiceCollection AddAvailyncAuth(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddHttpContextAccessor();
        services.AddProblemDetails();

        // Identity handles passwords, users, roles and account tokens.
        services.AddIdentity<ApplicationUser, ApplicationRole>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.SignIn.RequireConfirmedEmail = true;

            options.Password.RequiredLength = 10;
            options.Password.RequireDigit = false;
            options.Password.RequireLowercase = false;
            options.Password.RequireUppercase = false;
            options.Password.RequireNonAlphanumeric = false;

            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan =
                TimeSpan.FromMinutes(15);
            options.Lockout.AllowedForNewUsers = true;
        })
        .AddEntityFrameworkStores<AvailyncIdentityDbContext>()
        .AddDefaultTokenProviders();

        // Use cookies for browser-based authentication.
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "availync.auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;

            options.ExpireTimeSpan = TimeSpan.FromDays(7);
            options.SlidingExpiration = true;

            // APIs should return status codes instead of login redirects.
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode =
                    StatusCodes.Status401Unauthorized;

                return Task.CompletedTask;
            };

            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode =
                    StatusCodes.Status403Forbidden;

                return Task.CompletedTask;
            };
        });

        // Check security stamps periodically to invalidate old sessions.
        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = TimeSpan.FromMinutes(1);
        });

        // Require antiforgery validation for unsafe MVC requests.
        services.Configure<MvcOptions>(options =>
        {
            options.Filters.Add(
                new AutoValidateAntiforgeryTokenAttribute());
        });

        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-XSRF-TOKEN";

            options.Cookie.Name = "availync.csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
        });

        // Limit authentication endpoint requests by remote IP.
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode =
                StatusCodes.Status429TooManyRequests;

            options.AddPolicy(AuthRateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey:
                        context.Connection.RemoteIpAddress?.ToString()
                        ?? "unknown",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 30,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
        });

        // Authorization policies.
        services.AddAuthorization(options =>
        {
            options.AddPolicy(
                AuthPolicies.VerifiedActiveUser,
                policy => policy
                    .RequireAuthenticatedUser()
                    .AddRequirements(
                        new VerifiedActiveUserRequirement()));

            options.AddPolicy(
                AuthPolicies.Admin,
                policy => policy
                    .RequireAuthenticatedUser()
                    .AddRequirements(
                        new LiveAdminRequirement()));

            options.AddPolicy(
                AuthPolicies.Provider,
                policy => policy
                    .RequireAuthenticatedUser()
                    .AddRequirements(
                        new VerifiedActiveUserRequirement(),
                        new ActiveProviderRequirement()));
        });

        // Authorization handlers.
        services.AddScoped<
            IAuthorizationHandler,
            VerifiedActiveUserHandler>();

        services.AddScoped<
            IAuthorizationHandler,
            LiveAdminHandler>();

        services.AddScoped<
            IAuthorizationHandler,
            ActiveProviderHandler>();

        // Application services.
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<AccountService>();

        services.AddSingleton<ConfirmationCooldown>();

        // SqlConnectionFactory is registered in Program.cs.
        // The repository receives it through constructor injection.
        services.AddScoped<
            IProviderProfileRepository,
            ProviderProfileRepository>();

        // Development email sender only.
        string? emailProvider = configuration["Email:Provider"];

        if (environment.IsDevelopment() &&
            (string.IsNullOrWhiteSpace(emailProvider) ||
             string.Equals(
                 emailProvider,
                 "Console",
                 StringComparison.OrdinalIgnoreCase)))
        {
            services.TryAddScoped<
                IEmailSender,
                ConsoleEmailSender>();
        }
        else if (!services.Any(
            descriptor =>
                descriptor.ServiceType == typeof(IEmailSender)))
        {
            throw new InvalidOperationException(
                "Register a production IEmailSender implementation " +
                "before calling AddAvailyncAuth.");
        }

        services.AddHostedService<AdminSeedHostedService>();

        return services;
    }
}
