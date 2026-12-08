using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Availync.Api.Auth;
using Availync.Data;
using Availync.Identity;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.OAuth.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Extensions;

public static class AuthExtensions
{
    public const string AuthRateLimitPolicy = "AuthEndpoints";
    public const string AiRateLimitPolicy = "AiEndpoints";

    public static IServiceCollection AddAvailyncAuth(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddHttpContextAccessor();
        services.AddProblemDetails();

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

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "availync.auth";
            options.Cookie.HttpOnly = true;
            var cookieDomain = configuration["Authentication:CookieDomain"];
            if (!string.IsNullOrWhiteSpace(cookieDomain))
            {
                if (environment.IsProduction() && !cookieDomain.StartsWith(".", StringComparison.Ordinal))
                    throw new InvalidOperationException("Authentication:CookieDomain must be a parent-domain cookie such as .availync.com.");
                options.Cookie.Domain = cookieDomain;
            }
            options.Cookie.SecurePolicy = environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;

            options.Cookie.SameSite = environment.IsDevelopment()
                ? SameSiteMode.Lax
                : SameSiteMode.None;

            options.ExpireTimeSpan = TimeSpan.FromDays(7);
            options.SlidingExpiration = true;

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

        var googleClientId = configuration["Authentication:Google:ClientId"];
        var googleClientSecret = configuration["Authentication:Google:ClientSecret"];
        if (!string.IsNullOrWhiteSpace(googleClientId) &&
            !string.IsNullOrWhiteSpace(googleClientSecret))
        {
            services.AddAuthentication()
                .AddGoogle(GoogleDefaults.AuthenticationScheme, options =>
                {
                    options.ClientId = googleClientId;
                    options.ClientSecret = googleClientSecret;
                    options.SignInScheme = IdentityConstants.ExternalScheme;

                    options.ClaimActions.MapJsonKey("google_verified_email_v2", "verified_email");
                    options.ClaimActions.MapJsonKey("google_email_verified", "email_verified");
                    options.ClaimActions.MapJsonKey("google_hosted_domain", "hd");
                    options.ClaimActions.MapJsonKey("picture", "picture");
                    options.SaveTokens = false;
                });
        }

        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = TimeSpan.FromMinutes(1);
        });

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
            options.Cookie.SecurePolicy = environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            options.Cookie.SameSite = environment.IsDevelopment()
                ? SameSiteMode.Lax
                : SameSiteMode.None;
        });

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

            options.AddPolicy(AiRateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey:
                        context.User?.Identity?.Name
                        ?? context.Connection.RemoteIpAddress?.ToString()
                        ?? "unknown",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 30,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
        });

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

        services.AddScoped<
            IAuthorizationHandler,
            VerifiedActiveUserHandler>();

        services.AddScoped<
            IAuthorizationHandler,
            LiveAdminHandler>();

        services.AddScoped<
            IAuthorizationHandler,
            ActiveProviderHandler>();

        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<AccountService>();
        services.AddScoped<IProviderProfileRepository, ProviderProfileRepository>();

        services.AddHostedService<AdminSeedHostedService>();

        return services;
    }
}
