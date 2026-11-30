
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

    public static IServiceCollection AddAvailyncAuth(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddHttpContextAccessor();
        services.AddProblemDetails();

        // Identity owns the application cookie and user/role persistence.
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
            // SameSite=Lax supports localhost development; production cross-site
            // deployments require HTTPS and SameSite=None for credentialed CORS.
            options.Cookie.SameSite = environment.IsDevelopment()
                ? SameSiteMode.Lax
                : SameSiteMode.None;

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

        // Register Google OAuth only when both credentials are configured. The app can
        // still start in an unconfigured environment and returns 503 from the login route.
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
                    // GoogleOptions already requests openid, profile, and email scopes.
                    // Google user-info v2 uses verified_email; OIDC user-info uses email_verified.
                    options.ClaimActions.MapJsonKey("google_verified_email_v2", "verified_email");
                    options.ClaimActions.MapJsonKey("google_email_verified", "email_verified");
                    options.ClaimActions.MapJsonKey("google_hosted_domain", "hd");
                    options.ClaimActions.MapJsonKey("picture", "picture");
                    options.SaveTokens = false;
                });
        }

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
            options.Cookie.SecurePolicy = environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            options.Cookie.SameSite = environment.IsDevelopment()
                ? SameSiteMode.Lax
                : SameSiteMode.None;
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

        // Application services. Email delivery is intentionally not registered;
        // Google OAuth is the active sign-up/sign-in path until email is commissioned.
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<AccountService>();
        services.AddScoped<IProviderProfileRepository, ProviderProfileRepository>();

        services.AddHostedService<AdminSeedHostedService>();

        return services;
    }
}
