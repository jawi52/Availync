using Availync.Api.Extensions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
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
        Assert.Equal(SameSiteMode.None, antiforgeryOptions.Cookie.SameSite);

        var cookieOptionsMonitor = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>();
        var appCookie = cookieOptionsMonitor.Get(IdentityConstants.ApplicationScheme);
        Assert.Equal(CookieSecurePolicy.Always, appCookie.Cookie.SecurePolicy);
        Assert.Equal(SameSiteMode.None, appCookie.Cookie.SameSite);

        var antiforgery = provider.GetRequiredService<IAntiforgery>();
        var httpContext = new DefaultHttpContext { RequestServices = provider };
        httpContext.Request.Scheme = "http";
        httpContext.Request.Host = new HostString("availync.com");

        Assert.Throws<InvalidOperationException>(() => antiforgery.GetAndStoreTokens(httpContext));
    }
}
