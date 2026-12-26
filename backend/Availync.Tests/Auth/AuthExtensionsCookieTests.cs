using System.Net;
using Availync.Api.Extensions;
using Azure.Core;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Availync.Tests.Auth;

public sealed class AuthExtensionsCookieTests
{
    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Availync.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static ServiceProvider BuildServiceProvider(string environmentName)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DataProtection:BlobContainerUrl"] = "https://example.blob.core.windows.net/data-protection"
            })
            .Build();
        services.AddSingleton<IConfiguration>(config);
        services.AddAvailyncAuth(config, new TestHostEnvironment(environmentName));
        return services.BuildServiceProvider();
    }

    [Fact]
    public void Development_allows_http_antiforgery_and_auth_cookies_with_same_as_request()
    {
        using var provider = BuildServiceProvider(Environments.Development);

        var antiforgeryOptions = provider.GetRequiredService<IOptions<AntiforgeryOptions>>().Value;
        Assert.Equal(CookieSecurePolicy.SameAsRequest, antiforgeryOptions.Cookie.SecurePolicy);
        Assert.Equal(SameSiteMode.Lax, antiforgeryOptions.Cookie.SameSite);
        Assert.Equal("X-XSRF-TOKEN", antiforgeryOptions.HeaderName);

        var cookieOptionsMonitor = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>();
        var appCookie = cookieOptionsMonitor.Get(IdentityConstants.ApplicationScheme);
        Assert.Equal(CookieSecurePolicy.SameAsRequest, appCookie.Cookie.SecurePolicy);
        Assert.Equal(SameSiteMode.Lax, appCookie.Cookie.SameSite);

        var antiforgery = provider.GetRequiredService<IAntiforgery>();
        var httpContext = new DefaultHttpContext { RequestServices = provider };
        httpContext.Request.Scheme = "http";
        httpContext.Request.Host = new HostString("localhost", 5002);

        var tokens = antiforgery.GetAndStoreTokens(httpContext);
        Assert.False(string.IsNullOrWhiteSpace(tokens.RequestToken));
    }

    [Fact]
    public void Production_enforces_always_secure_cookies_and_rejects_non_ssl_antiforgery()
    {
        using var provider = BuildServiceProvider(Environments.Production);

        var antiforgeryOptions = provider.GetRequiredService<IOptions<AntiforgeryOptions>>().Value;
        Assert.Equal(CookieSecurePolicy.Always, antiforgeryOptions.Cookie.SecurePolicy);
        Assert.Equal(SameSiteMode.Lax, antiforgeryOptions.Cookie.SameSite);

        var cookieOptionsMonitor = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>();
        var appCookie = cookieOptionsMonitor.Get(IdentityConstants.ApplicationScheme);
        Assert.Equal(CookieSecurePolicy.Always, appCookie.Cookie.SecurePolicy);
        Assert.Equal(SameSiteMode.Lax, appCookie.Cookie.SameSite);

        var antiforgery = provider.GetRequiredService<IAntiforgery>();
        var httpContext = new DefaultHttpContext { RequestServices = provider };
        httpContext.Request.Scheme = "http";
        httpContext.Request.Host = new HostString("availync.com");

        Assert.Throws<InvalidOperationException>(() => antiforgery.GetAndStoreTokens(httpContext));
    }

    private sealed class StubTokenCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
            => new("stub", DateTimeOffset.UtcNow.AddHours(1));
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
            => ValueTask.FromResult(new AccessToken("stub", DateTimeOffset.UtcNow.AddHours(1)));
    }

    [Fact]
    public void ResolveDataProtectionBlobClient_appends_keys_xml_for_container_only_url()
    {
        var containerUri = new Uri("https://availyncuzairstorage2026.blob.core.windows.net/dataprotection");
        var client = AuthExtensions.ResolveDataProtectionBlobClient(containerUri, new StubTokenCredential());

        Assert.Equal("dataprotection", client.BlobContainerName);
        Assert.Equal("keys.xml", client.Name);
        Assert.Equal("https://availyncuzairstorage2026.blob.core.windows.net/dataprotection/keys.xml", client.Uri.ToString());
    }

    [Fact]
    public void ResolveDataProtectionBlobClient_preserves_explicit_blob_url()
    {
        var blobUri = new Uri("https://availyncuzairstorage2026.blob.core.windows.net/dataprotection/custom-keys.xml");
        var client = AuthExtensions.ResolveDataProtectionBlobClient(blobUri, new StubTokenCredential());

        Assert.Equal("dataprotection", client.BlobContainerName);
        Assert.Equal("custom-keys.xml", client.Name);
    }

    [Fact]
    public async Task Production_forwarded_headers_trust_aca_cgnat_proxy_but_reject_untrusted_public_ip()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-XSRF-TOKEN";
            options.Cookie.Name = "availync.csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
        });
        services.AddDataProtection();

        using var provider = services.BuildServiceProvider();
        var antiforgery = provider.GetRequiredService<IAntiforgery>();

        var forwardedOptions = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost,
            ForwardLimit = 2
        };
        forwardedOptions.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("100.64.0.0"), 10));

        var middleware = new ForwardedHeadersMiddleware(
            next: _ => Task.CompletedTask,
            loggerFactory: provider.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>(),
            options: Options.Create(forwardedOptions));

        var acaContext = new DefaultHttpContext { RequestServices = provider };
        acaContext.Connection.RemoteIpAddress = IPAddress.Parse("100.100.12.5");
        acaContext.Request.Scheme = "http";
        acaContext.Request.Host = new HostString("100.100.12.5", 8080);
        acaContext.Request.Headers["X-Forwarded-Proto"] = "https";
        acaContext.Request.Headers["X-Forwarded-Host"] = "availync.app";
        acaContext.Request.Headers["X-Forwarded-For"] = "203.0.113.42, 10.0.0.5";

        await middleware.Invoke(acaContext);
        Assert.True(acaContext.Request.IsHttps);
        Assert.Equal("availync.app", acaContext.Request.Host.Host);
        var tokens = antiforgery.GetAndStoreTokens(acaContext);
        Assert.False(string.IsNullOrWhiteSpace(tokens.RequestToken));

        var untrustedContext = new DefaultHttpContext { RequestServices = provider };
        untrustedContext.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.10");
        untrustedContext.Request.Scheme = "http";
        untrustedContext.Request.Host = new HostString("availync.app");
        untrustedContext.Request.Headers["X-Forwarded-Proto"] = "https";

        await middleware.Invoke(untrustedContext);
        Assert.False(untrustedContext.Request.IsHttps);
        Assert.Throws<InvalidOperationException>(() => antiforgery.GetAndStoreTokens(untrustedContext));
    }
}

// Verifies cookie security flags, SameSite-Lax defaults, Data Protection blob paths, and forwarded-header trust.
