using Availync.Api.AI;
using Availync.Api.Dev;
using Availync.Api.Extensions;
using Availync.Api.Hubs;
using Availync.Api.Marketplace;
using Availync.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;
using Dapper;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddDotEnvIfPresent(builder.Environment.ContentRootPath, Directory.GetCurrentDirectory());
builder.Configuration.AddEnvironmentVariables();

builder.Services.AddControllersWithViews()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(
            new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddSignalR();
builder.Services.AddOpenApi();

var trustedProxyAddresses = builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>()
    ?? Array.Empty<string>();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.ForwardLimit = builder.Configuration.GetValue<int?>("ReverseProxy:ForwardLimit") ?? 1;
    foreach (var proxyAddress in trustedProxyAddresses)
    {
        if (!IPAddress.TryParse(proxyAddress, out var address))
            throw new InvalidOperationException($"ReverseProxy:KnownProxies contains an invalid IP address: {proxyAddress}");
        options.KnownProxies.Add(address);
    }

    if (builder.Environment.IsProduction() && trustedProxyAddresses.Length == 0)
    {
        foreach (var network in new[]
        {
            new { Address = IPAddress.Parse("10.0.0.0"), Prefix = 8 },
            new { Address = IPAddress.Parse("100.64.0.0"), Prefix = 10 },
            new { Address = IPAddress.Parse("169.254.0.0"), Prefix = 16 },
            new { Address = IPAddress.Parse("172.16.0.0"), Prefix = 12 },
            new { Address = IPAddress.Parse("192.168.0.0"), Prefix = 16 }
        })
        {
            options.KnownIPNetworks.Add(new System.Net.IPNetwork(network.Address, network.Prefix));
        }
    }
});

var allowedOrigins = builder.Configuration.GetSection("Frontend:AllowedOrigins").Get<string[]>()
    ?? (builder.Environment.IsDevelopment()
        ? new[] { "http://localhost:5173" }
        : Array.Empty<string>());
if (allowedOrigins.Any(origin => origin == "*"))
    throw new InvalidOperationException("Frontend:AllowedOrigins cannot contain '*'.");
if (!builder.Environment.IsDevelopment() && allowedOrigins.Length == 0)
    throw new InvalidOperationException("Configure at least one exact Frontend:AllowedOrigins entry for production.");
foreach (var origin in allowedOrigins)
{
    if (!Uri.TryCreate(origin, UriKind.Absolute, out var parsedOrigin) ||
        (parsedOrigin.Scheme != Uri.UriSchemeHttps && parsedOrigin.Scheme != Uri.UriSchemeHttp) ||
        (builder.Environment.IsProduction() && parsedOrigin.Scheme != Uri.UriSchemeHttps) ||
        !string.Equals(parsedOrigin.GetLeftPart(UriPartial.Authority), origin, StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException($"Frontend:AllowedOrigins contains an invalid origin: {origin}");
}
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy =>
{
    if (allowedOrigins.Length > 0)
        policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Configure ConnectionStrings:DefaultConnection using user-secrets or the ConnectionStrings__DefaultConnection environment variable.");
}

builder.Services.AddSingleton(new Availync.Data.SqlConnectionFactory(connectionString));

builder.Services.AddDbContext<
    Availync.Identity.AvailyncIdentityDbContext>(
    options =>
        options.UseSqlServer(
            builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddMarketplaceServices();

builder.Services.AddAvailyncAuth(
    builder.Configuration,
    builder.Environment);
builder.Services.AddAvailyncPasswordReset(
    builder.Configuration,
    builder.Environment);

builder.Services.AddAvailyncEngineHost();

builder.Services.AddAvailyncAvailability();
builder.Services.AddAvailyncCatalogue();

builder.Services.AddAvailyncTeamBuilder();
builder.Services.AddAvailyncAi(builder.Configuration);

var app = builder.Build();

if (await app.UseDemoSeederAsync(args))
{
    return;
}

var enableStartupDbInit = app.Configuration.GetValue<bool>("Database:EnableStartupInitialization");
var activationConnectionFactory = app.Services.GetRequiredService<Availync.Data.SqlConnectionFactory>();
const int maxDbStartupAttempts = 5;
for (int attempt = 1; ; attempt++)
{
    try
    {
        await using var activationConnection = activationConnectionFactory.Create();
        await activationConnection.OpenAsync();

        if (enableStartupDbInit && !app.Environment.IsProduction())
        {
            const string reconcileProviderActivationSql = """
                UPDATE dbo.ProviderProfiles
                SET profile_status = CASE
                    WHEN profile_status = 'Suspended' THEN 'Suspended'
                    WHEN EXISTS (SELECT 1 FROM dbo.ProviderServices WHERE provider_user_id = ProviderProfiles.user_id AND is_active = 1)
                     AND EXISTS (SELECT 1 FROM dbo.ProviderAvailabilityRules WHERE provider_user_id = ProviderProfiles.user_id)
                        THEN 'Active'
                    ELSE 'Draft'
                END,
                updated_at = SYSUTCDATETIME()
                WHERE profile_status <> 'Suspended';
                """;
            await activationConnection.ExecuteAsync(reconcileProviderActivationSql);
            await NotificationMessagingSchemaInitializer.EnsureCreatedAsync(activationConnection);

            using var scope = app.Services.CreateScope();
            var locationRepo = scope.ServiceProvider.GetRequiredService<Availync.Data.Locations.ILocationRepository>();
            await locationRepo.EnsureBaselineSeedAsync();
        }
        else
        {
            var existingTables = (await activationConnection.QueryAsync<string>(
                """
                SELECT TABLE_NAME
                FROM INFORMATION_SCHEMA.TABLES
                WHERE TABLE_SCHEMA = 'dbo'
                """)).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var expectedTables = new List<string>
            {
                "ProviderProfiles", "ProviderServices", "ProviderAvailabilityRules",
                "Notifications", "Conversations", "Messages",
                "AdminAnnouncements", "AdminAnnouncementDeliveries", "NotificationOutbox",
                "AdminAuditLogs", "Locations", "LocationImportBatches",
                "UserConsentLogs", "AiUsageLedger", "AdminAiRuntimeSettings"
            };
            if (string.Equals(app.Configuration["Otp:StoreMode"]?.Trim(), "SqlServer", StringComparison.OrdinalIgnoreCase))
                expectedTables.Add("AuthOtpCodes");
            var missingTables = expectedTables.Where(t => !existingTables.Contains(t)).ToArray();
            if (missingTables.Length > 0)
            {
                app.Logger.LogWarning(
                    "Database startup read-only check detected missing dbo tables ({MissingTables}). Startup DDL/seeding is disabled by Database:EnableStartupInitialization=false; apply reviewed SQL scripts manually when authorized.",
                    string.Join(", ", missingTables));
            }
            else
            {
                app.Logger.LogInformation("Database startup read-only check passed: all expected dbo tables are present.");
            }
        }
        break;
    }
    catch (Exception ex) when (attempt < maxDbStartupAttempts && (ex is Microsoft.Data.SqlClient.SqlException || ex is TimeoutException))
    {
        var delay = TimeSpan.FromMilliseconds(Math.Min(5000, 500 * Math.Pow(2, attempt - 1)));
        app.Logger.LogWarning(ex, "Transient database startup error on attempt {Attempt}/{MaxAttempts}. Retrying in {DelayMs}ms.",
            attempt, maxDbStartupAttempts, (int)delay.TotalMilliseconds);
        await Task.Delay(delay);
    }
}

app.UseForwardedHeaders();

// Protect authentication endpoints from search-engine indexing and redirect www.<canonical>
// requests cleanly to the canonical origin while preserving OAuth query parameters.
var canonicalBaseUrl = app.Configuration["Frontend:BaseUrl"]?.TrimEnd('/');
Uri.TryCreate(canonicalBaseUrl, UriKind.Absolute, out var canonicalUri);
var canonicalApexHost = canonicalUri?.Host;
var canonicalAllowedOrigins = app.Configuration.GetSection("Frontend:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
var canonicalHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
if (!string.IsNullOrWhiteSpace(canonicalApexHost) && !canonicalApexHost.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
    canonicalHosts.Add(canonicalApexHost);
foreach (var origin in canonicalAllowedOrigins)
{
    if (Uri.TryCreate(origin, UriKind.Absolute, out var oUri) &&
        !oUri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(oUri.Host, "localhost", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(oUri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase))
    {
        canonicalHosts.Add(oUri.Host);
    }
}

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["Permissions-Policy"] = "camera=(), microphone=(), payment=(), usb=(), geolocation=(self)";
    headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; worker-src 'self' blob:; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; font-src 'self' https://fonts.gstatic.com data:; img-src 'self' data: blob: https://tiles.openfreemap.org https://*.openfreemap.org https://*.tile.openstreetmap.org https://*.openstreetmap.org https://lh3.googleusercontent.com https://*.googleusercontent.com; connect-src 'self' wss: ws: https://tiles.openfreemap.org https://*.openfreemap.org https://*.tile.openstreetmap.org https://tile.openstreetmap.org https://router.project-osrm.org https://nominatim.openstreetmap.org; frame-ancestors 'none'; base-uri 'self'; form-action 'self' https://accounts.google.com; object-src 'none';";

    var path = context.Request.Path;
    if (path.StartsWithSegments("/api/auth", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/api/admin/auth", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    }

    var host = context.Request.Host.Host;
    if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && host.Length > 4)
    {
        var apexHost = host[4..];
        if (canonicalHosts.Contains(apexHost))
        {
            var queryString = context.Request.QueryString.Value ?? string.Empty;
            if (context.Request.Query.ContainsKey("returnOrigin"))
            {
                var updated = new List<KeyValuePair<string, string?>>();
                foreach (var kvp in context.Request.Query)
                {
                    if (string.Equals(kvp.Key, "returnOrigin", StringComparison.OrdinalIgnoreCase))
                    {
                        var val = kvp.Value.ToString();
                        if (Uri.TryCreate(val, UriKind.Absolute, out var retUri) &&
                            string.Equals(retUri.Host, host, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(retUri.GetLeftPart(UriPartial.Authority), val.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                        {
                            val = $"{Uri.UriSchemeHttps}://{apexHost}";
                        }
                        updated.Add(new KeyValuePair<string, string?>(kvp.Key, val));
                    }
                    else
                    {
                        foreach (var v in kvp.Value)
                            updated.Add(new KeyValuePair<string, string?>(kvp.Key, v));
                    }
                }
                queryString = QueryString.Create(updated).Value ?? string.Empty;
            }

            var target = $"{Uri.UriSchemeHttps}://{apexHost}{context.Request.PathBase}{path}{queryString}";
            var statusCode = HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)
                ? StatusCodes.Status301MovedPermanently
                : StatusCodes.Status308PermanentRedirect;
            context.Response.StatusCode = statusCode;
            context.Response.Headers.Location = target;
            return;
        }
    }

    await next();
});

app.UseExceptionHandler(exceptionApp =>
{
    exceptionApp.Run(async context =>
    {
        var exceptionFeature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        if (exceptionFeature?.Error is not null)
        {
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("Availync.GlobalExceptionHandler");
            logger.LogError(
                exceptionFeature.Error,
                "Unhandled exception for {Method} {Path}. TraceId={TraceId}",
                context.Request.Method,
                context.Request.Path.Value,
                context.TraceIdentifier);
        }

        if (context.Response.HasStarted)
            return;

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(new Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "An unexpected error occurred.",
            Detail = "The server encountered an unexpected error. Please try again.",
            Extensions = { ["traceId"] = context.TraceIdentifier }
        });
    });
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    app.UseHsts();
}

if (app.Environment.IsDevelopment() ||
    !string.IsNullOrWhiteSpace(app.Configuration["HTTPS_PORTS"]) ||
    app.Configuration.GetValue<int?>("HttpsRedirection:HttpsPort") is not null)
{
    app.UseHttpsRedirection();
}

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRouting();

app.UseCors("Frontend");

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<NotificationHub>("/hubs/notifications");
app.MapHub<ChatHub>("/hubs/chat");

var spaIndex = Path.Combine(
    app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"),
    "index.html");
if (File.Exists(spaIndex))
{
    app.MapFallbackToFile("index.html");
}

app.Run();

public partial class Program { }

// Bootstraps Availync services, bounded DB startup checks, security headers, canonical redirects, SignalR hubs, and SPA fallback.
