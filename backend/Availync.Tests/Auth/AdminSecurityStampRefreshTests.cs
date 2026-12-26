using System.Security.Claims;
using Availync.Api.Auth;
using Availync.Api.Extensions;
using Availync.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Availync.Tests.Auth;

public sealed class AdminSecurityStampRefreshTests
{
    [Fact]
    public async Task Verified_admin_mfa_claim_survives_security_stamp_principal_refresh_and_passes_LiveAdminHandler()
    {
        var admin = MakeUser(1, "admin@availync.local", isActive: true, emailConfirmed: true, twoFactorEnabled: true, stamp: "stamp-1");
        using var harness = CreateHarness(admin, ["Admin"]);

        var oldPrincipal = BuildPrincipal(admin.Id, "Admin", admin.SecurityStamp!, includeMfa: true);
        var context = BuildCookieContext(harness.Services, oldPrincipal, issuedAgo: TimeSpan.FromMinutes(2));

        await harness.Validator.ValidateAsync(context);

        Assert.NotNull(context.Principal);
        Assert.True(context.ShouldRenew);
        Assert.True(context.Principal!.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue));
        Assert.True(context.Principal.IsInRole("Admin"));
        Assert.True(await EvaluateLiveAdminPolicyAsync(harness.Services, context.Principal));
    }

    [Fact]
    public async Task Admin_without_mfa_claim_does_not_acquire_it_on_refresh_and_is_denied()
    {
        var admin = MakeUser(2, "admin-no-mfa@availync.local", isActive: true, emailConfirmed: true, twoFactorEnabled: true, stamp: "stamp-2");
        using var harness = CreateHarness(admin, ["Admin"]);

        var oldPrincipal = BuildPrincipal(admin.Id, "Admin", admin.SecurityStamp!, includeMfa: false);
        var context = BuildCookieContext(harness.Services, oldPrincipal, issuedAgo: TimeSpan.FromMinutes(2));

        await harness.Validator.ValidateAsync(context);

        Assert.NotNull(context.Principal);
        Assert.False(context.Principal!.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue));
        Assert.False(await EvaluateLiveAdminPolicyAsync(harness.Services, context.Principal));
    }

    [Theory]
    [InlineData("Customer")]
    [InlineData("Provider")]
    public async Task Customer_and_provider_never_retain_or_acquire_admin_mfa_claim_on_refresh(string role)
    {
        var user = MakeUser(3, "ordinary@availync.local", isActive: true, emailConfirmed: true, twoFactorEnabled: true, stamp: "stamp-3");
        using var harness = CreateHarness(user, [role]);

        var oldPrincipal = BuildPrincipal(user.Id, role, user.SecurityStamp!, includeMfa: true);
        var context = BuildCookieContext(harness.Services, oldPrincipal, issuedAgo: TimeSpan.FromMinutes(2));

        await harness.Validator.ValidateAsync(context);

        Assert.NotNull(context.Principal);
        Assert.False(context.Principal!.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue));
        Assert.False(await EvaluateLiveAdminPolicyAsync(harness.Services, context.Principal));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Suspended_or_unconfirmed_admin_remains_denied_by_LiveAdminHandler_even_with_mfa_claim(
        bool isActive,
        bool emailConfirmed)
    {
        var admin = MakeUser(4, "blocked-admin@availync.local", isActive: isActive, emailConfirmed: emailConfirmed, twoFactorEnabled: true, stamp: "stamp-4");
        using var harness = CreateHarness(admin, ["Admin"]);

        var oldPrincipal = BuildPrincipal(admin.Id, "Admin", admin.SecurityStamp!, includeMfa: true);
        var context = BuildCookieContext(harness.Services, oldPrincipal, issuedAgo: TimeSpan.FromMinutes(2));

        await harness.Validator.ValidateAsync(context);

        Assert.NotNull(context.Principal);
        Assert.False(await EvaluateLiveAdminPolicyAsync(harness.Services, context.Principal!));
    }

    [Fact]
    public async Task Security_stamp_change_rejects_admin_principal_even_with_mfa_claim()
    {
        var admin = MakeUser(5, "rotated-admin@availync.local", isActive: true, emailConfirmed: true, twoFactorEnabled: true, stamp: "new-stamp");
        using var harness = CreateHarness(admin, ["Admin"]);

        var oldPrincipal = BuildPrincipal(admin.Id, "Admin", "stale-stamp", includeMfa: true);
        var context = BuildCookieContext(harness.Services, oldPrincipal, issuedAgo: TimeSpan.FromMinutes(2));

        await harness.Validator.ValidateAsync(context);

        Assert.Null(context.Principal);
        Assert.False(context.ShouldRenew);
    }

    [Fact]
    public async Task Admin_role_revoked_drops_mfa_claim_on_refresh_and_is_denied()
    {
        var demoted = MakeUser(6, "demoted@availync.local", isActive: true, emailConfirmed: true, twoFactorEnabled: true, stamp: "stamp-6");
        using var harness = CreateHarness(demoted, ["Customer"]);

        var oldPrincipal = BuildPrincipal(demoted.Id, "Admin", demoted.SecurityStamp!, includeMfa: true);
        var context = BuildCookieContext(harness.Services, oldPrincipal, issuedAgo: TimeSpan.FromMinutes(2));

        await harness.Validator.ValidateAsync(context);

        Assert.NotNull(context.Principal);
        Assert.False(context.Principal!.IsInRole("Admin"));
        Assert.False(context.Principal.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue));
        Assert.False(await EvaluateLiveAdminPolicyAsync(harness.Services, context.Principal));
    }

    private static async Task<bool> EvaluateLiveAdminPolicyAsync(IServiceProvider sp, ClaimsPrincipal principal)
    {
        var requirement = new LiveAdminRequirement();
        var authContext = new AuthorizationHandlerContext([requirement], principal, resource: null);
        var handler = new LiveAdminHandler(sp.GetRequiredService<UserManager<ApplicationUser>>());
        await handler.HandleAsync(authContext);
        return authContext.HasSucceeded;
    }

    private static CookieValidatePrincipalContext BuildCookieContext(
        IServiceProvider sp,
        ClaimsPrincipal principal,
        TimeSpan issuedAgo)
    {
        var httpContext = new DefaultHttpContext { RequestServices = sp };
        sp.GetRequiredService<IHttpContextAccessor>().HttpContext = httpContext;
        var scheme = new AuthenticationScheme(
            IdentityConstants.ApplicationScheme,
            IdentityConstants.ApplicationScheme,
            typeof(CookieAuthenticationHandler));
        var props = new AuthenticationProperties
        {
            IssuedUtc = DateTimeOffset.UtcNow - issuedAgo
        };
        var ticket = new AuthenticationTicket(principal, props, IdentityConstants.ApplicationScheme);
        return new CookieValidatePrincipalContext(httpContext, scheme, new CookieAuthenticationOptions(), ticket);
    }

    private static ClaimsPrincipal BuildPrincipal(int userId, string role, string securityStamp, bool includeMfa)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Role, role),
            new(new IdentityOptions().ClaimsIdentity.SecurityStampClaimType, securityStamp)
        };
        if (includeMfa)
            claims.Add(new Claim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, IdentityConstants.ApplicationScheme));
    }

    private static ApplicationUser MakeUser(
        int id,
        string email,
        bool isActive,
        bool emailConfirmed,
        bool twoFactorEnabled,
        string stamp) => new()
    {
        Id = id,
        UserName = email,
        Email = email,
        DisplayName = $"User {id}",
        IsActive = isActive,
        EmailConfirmed = emailConfirmed,
        TwoFactorEnabled = twoFactorEnabled,
        SecurityStamp = stamp
    };

    private static TestHarness CreateHarness(ApplicationUser user, string[] roles)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=(localdb)\\mssqllocaldb;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True;"
            })
            .Build();
        services.AddSingleton<IConfiguration>(config);
        services.AddAvailyncAuth(config, new StubHostEnv());

        var store = new SingleUserStore(user);
        var roleMap = roles.ToList();
        services.AddSingleton<IUserStore<ApplicationUser>>(store);
        services.AddScoped<UserManager<ApplicationUser>>(sp => new StubUserManager(
            store,
            roleMap,
            sp.GetRequiredService<IOptions<IdentityOptions>>(),
            sp));
        services.AddSingleton<IAuthenticationService, StubAuthenticationService>();
        services.AddScoped<SignInManager<ApplicationUser>>(sp => new StubSignInManager(
            sp.GetRequiredService<UserManager<ApplicationUser>>(),
            sp.GetRequiredService<IHttpContextAccessor>(),
            sp.GetRequiredService<IOptions<IdentityOptions>>(),
            sp.GetRequiredService<IAuthenticationSchemeProvider>()));

        var provider = services.BuildServiceProvider();
        var validator = provider.GetRequiredService<ISecurityStampValidator>();
        return new TestHarness(provider, validator);
    }

    private sealed class TestHarness(ServiceProvider services, ISecurityStampValidator validator) : IDisposable
    {
        public IServiceProvider Services => services;
        public ISecurityStampValidator Validator => validator;
        public void Dispose() => services.Dispose();
    }

    private sealed class StubHostEnv : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Availync.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class SingleUserStore(ApplicationUser user) : IUserStore<ApplicationUser>
    {
        public void Dispose() { }
        public Task<string> GetUserIdAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.Id.ToString());
        public Task<string?> GetUserNameAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.UserName);
        public Task SetUserNameAsync(ApplicationUser u, string? userName, CancellationToken ct) => Task.CompletedTask;
        public Task<string?> GetNormalizedUserNameAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.UserName?.ToUpperInvariant());
        public Task SetNormalizedUserNameAsync(ApplicationUser u, string? normalizedName, CancellationToken ct) => Task.CompletedTask;
        public Task<IdentityResult> CreateAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> UpdateAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> DeleteAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public Task<ApplicationUser?> FindByIdAsync(string userId, CancellationToken ct) =>
            Task.FromResult<ApplicationUser?>(user.Id.ToString() == userId ? user : null);
        public Task<ApplicationUser?> FindByNameAsync(string normalizedUserName, CancellationToken ct) =>
            Task.FromResult<ApplicationUser?>(string.Equals(user.UserName, normalizedUserName, StringComparison.OrdinalIgnoreCase) ? user : null);
    }

    private sealed class StubUserManager(
        SingleUserStore store,
        List<string> roles,
        IOptions<IdentityOptions> options,
        IServiceProvider services)
        : UserManager<ApplicationUser>(
            store,
            options,
            new PasswordHasher<ApplicationUser>(),
            [], [], new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            services,
            NullLogger<UserManager<ApplicationUser>>.Instance)
    {
        public override bool SupportsUserSecurityStamp => true;

        public override Task<ApplicationUser?> FindByIdAsync(string userId) => store.FindByIdAsync(userId, CancellationToken.None);
        public override Task<string> GetSecurityStampAsync(ApplicationUser user) => Task.FromResult(user.SecurityStamp ?? string.Empty);
        public override Task<bool> IsInRoleAsync(ApplicationUser user, string role) =>
            Task.FromResult(roles.Any(r => string.Equals(r, role, StringComparison.OrdinalIgnoreCase)));
        public override Task<IList<string>> GetRolesAsync(ApplicationUser user) =>
            Task.FromResult<IList<string>>(roles.ToList());
        public override Task<bool> GetTwoFactorEnabledAsync(ApplicationUser user) =>
            Task.FromResult(user.TwoFactorEnabled);
    }

    private sealed class StubSignInManager(
        UserManager<ApplicationUser> users,
        IHttpContextAccessor accessor,
        IOptions<IdentityOptions> options,
        IAuthenticationSchemeProvider schemes)
        : SignInManager<ApplicationUser>(
            users,
            accessor,
            new StubClaimsFactory(),
            options,
            NullLogger<SignInManager<ApplicationUser>>.Instance,
            schemes,
            new DefaultUserConfirmation<ApplicationUser>())
    {
        public override async Task<ClaimsPrincipal> CreateUserPrincipalAsync(ApplicationUser user)
        {
            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(Options.ClaimsIdentity.SecurityStampClaimType, user.SecurityStamp ?? string.Empty)
            ], IdentityConstants.ApplicationScheme);

            foreach (var role in await UserManager.GetRolesAsync(user))
                identity.AddClaim(new Claim(ClaimTypes.Role, role));

            return new ClaimsPrincipal(identity);
        }
    }

    private sealed class StubClaimsFactory()
        : IUserClaimsPrincipalFactory<ApplicationUser>
    {
        public Task<ClaimsPrincipal> CreateAsync(ApplicationUser user) =>
            Task.FromResult(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())],
                IdentityConstants.ApplicationScheme)));
    }

    private sealed class StubAuthenticationService : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }
}

// Verifies SecurityStampValidator preserves verified Admin MFA claims without granting them to non-admins or unverified sessions.
