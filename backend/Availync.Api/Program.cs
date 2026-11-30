
using Availync.Api.Dev;
using Availync.Api.Extensions;
using Availync.Api.Marketplace;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;
using Dapper;

var builder = WebApplication.CreateBuilder(args);

// Register MVC controllers (with antiforgery filter services) and OpenAPI.
builder.Services.AddControllersWithViews();
builder.Services.AddOpenApi();

// Trust forwarded host/protocol only from explicitly configured reverse proxies.
var trustedProxyAddresses = builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>()
    ?? Array.Empty<string>();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.ForwardLimit = 1;
    foreach (var proxyAddress in trustedProxyAddresses)
    {
        if (!IPAddress.TryParse(proxyAddress, out var address))
            throw new InvalidOperationException($"ReverseProxy:KnownProxies contains an invalid IP address: {proxyAddress}");
        options.KnownProxies.Add(address);
    }
});

// Never combine credentialed CORS with wildcard origins. Configure production
// origins through Frontend:AllowedOrigins (environment variables supported).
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

// Register the concrete SQL connection factory.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Configure ConnectionStrings:DefaultConnection using user-secrets or the ConnectionStrings__DefaultConnection environment variable.");
}

builder.Services.AddSingleton(new Availync.Data.SqlConnectionFactory(connectionString));

// Identity database.
builder.Services.AddDbContext<
    Availync.Identity.AvailyncIdentityDbContext>(
    options =>
        options.UseSqlServer(
            builder.Configuration.GetConnectionString("DefaultConnection")));

// Register marketplace services.
builder.Services.AddMarketplaceServices();

// Register authentication and authorization.
builder.Services.AddAvailyncAuth(
    builder.Configuration,
    builder.Environment);

// Register the singleton search engine host and provider refresher.
builder.Services.AddAvailyncEngineHost();

// Register availability services.
builder.Services.AddAvailyncAvailability();
builder.Services.AddAvailyncCatalogue();

// Register team builder.
builder.Services.AddAvailyncTeamBuilder();

var app = builder.Build();

if (await app.UseDemoSeederAsync(args))
{
    return;
}

// Reconcile legacy provider states on startup so profiles activated under the old
// listing-only rule cannot remain publicly discoverable without weekly availability.
// Suspended profiles are deliberately excluded from automatic reactivation.
var activationConnectionFactory = app.Services.GetRequiredService<Availync.Data.SqlConnectionFactory>();
await using (var activationConnection = activationConnectionFactory.Create())
{
    await activationConnection.OpenAsync();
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
}

// Configure the request pipeline. Forwarded headers must run before HTTPS redirection,
// OAuth redirect URI generation, authentication, and host-sensitive middleware.
app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRouting();

app.UseCors("Frontend");

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Required for integration testing with WebApplicationFactory.
app.Run();

public partial class Program { }
