using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Availync.Api.Auth;
using Availync.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkiaSharp;
using ZXing.SkiaSharp;

namespace Availync.Tests.Auth;

public sealed class AdminMfaQrAndTotpTests
{
    [Fact]
    public async Task GetMfaSetup_generates_real_decodable_png_qr_matching_provisioning_uri_and_no_store_header()
    {
        var harness = CreateHarness(email: "mfa-decode-test@availync.local", isAdmin: true, twoFactorEnabled: false);

        var loginRes = await harness.Controller.Login(
            new AdminAuthController.AdminLoginRequest("mfa-decode-test@availync.local", "StrongAdmin#123"),
            CancellationToken.None);
        var loginOk = Assert.IsType<OkObjectResult>(loginRes);
        Assert.Equal("mfa_setup_required", GetString(loginOk.Value!, "status"));
        var setupToken = GetString(loginOk.Value!, "setupToken");

        // Verify HttpOnly setup cookie is issued on login
        var setCookie = harness.Controller.Response.Headers.SetCookie.ToString();
        Assert.Contains("availync.admin.mfa.setup=", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);

        var setupRes = await harness.Controller.GetMfaSetup(new AdminAuthController.MfaSetupInitRequest(setupToken));
        var setupOk = Assert.IsType<OkObjectResult>(setupRes);

        Assert.Contains("no-store", harness.Controller.Response.Headers.CacheControl.ToString(), StringComparison.OrdinalIgnoreCase);

        var accountEmail = GetString(setupOk.Value!, "accountEmail");
        var issuer = GetString(setupOk.Value!, "issuer");
        var sharedKey = GetString(setupOk.Value!, "sharedKey");
        var authenticatorUri = GetString(setupOk.Value!, "authenticatorUri");
        var qrCodeDataUrl = GetString(setupOk.Value!, "qrCodeDataUrl");

        Assert.Equal("mfa-decode-test@availync.local", accountEmail);
        Assert.Equal("Availync", issuer);
        Assert.StartsWith("data:image/png;base64,", qrCodeDataUrl);

        // Decode actual PNG QR image with ZXing.Net + ImageSharp
        var pngBytes = Convert.FromBase64String(qrCodeDataUrl["data:image/png;base64,".Length..]);
        Assert.True(pngBytes.Length > 200);
        var decodedText = DecodeQrFromPngBytes(pngBytes);
        Assert.Equal(authenticatorUri, decodedText);

        // Validate standard Google Authenticator Key URI format
        var uri = new Uri(decodedText);
        Assert.Equal("otpauth", uri.Scheme);
        Assert.Equal("totp", uri.Host);
        Assert.Equal("/Availync:mfa-decode-test%40availync.local", uri.AbsolutePath);
        var query = ParseQuery(uri.Query);
        Assert.Equal("Availync", query["issuer"]);
        Assert.Equal("SHA1", query["algorithm"]);
        Assert.Equal("6", query["digits"]);
        Assert.Equal("30", query["period"]);
        Assert.Equal(sharedKey.Replace(" ", string.Empty).ToUpperInvariant(), query["secret"]);
        Assert.False(harness.User.TwoFactorEnabled);
    }

    [Fact]
    public async Task GetMfaSetup_repeat_and_httponly_cookie_restore_preserve_exact_same_secret_and_qr()
    {
        var harness = CreateHarness(email: "mfa-repeat-test@availync.local", isAdmin: true, twoFactorEnabled: false);

        var loginOk = Assert.IsType<OkObjectResult>(await harness.Controller.Login(
            new AdminAuthController.AdminLoginRequest("mfa-repeat-test@availync.local", "StrongAdmin#123"),
            CancellationToken.None));
        var setupToken = GetString(loginOk.Value!, "setupToken");

        // Extract setup cookie value AFTER GetMfaSetup (which appends the refreshed cookie if key was newly generated)
        var rawSetCookies = harness.Controller.Response.Headers.SetCookie;
        var cookiePair = rawSetCookies[^1]!.Split(';', 2)[0];

        var first = Assert.IsType<OkObjectResult>(await harness.Controller.GetMfaSetup(
            new AdminAuthController.MfaSetupInitRequest(setupToken)));
        var firstKey = GetString(first.Value!, "sharedKey");
        var firstUri = GetString(first.Value!, "authenticatorUri");
        var firstQr = GetString(first.Value!, "qrCodeDataUrl");
        var afterFirstCookies = harness.Controller.Response.Headers.SetCookie;
        if (afterFirstCookies.Count > 0)
            cookiePair = afterFirstCookies[^1]!.Split(';', 2)[0];

        // Click "Show QR Code Again" with active token (if key generation refreshed the SecurityStamp token, use it)
        var refreshedToken = GetOptionalString(first.Value!, "setupToken") ?? setupToken;
        var second = Assert.IsType<OkObjectResult>(await harness.Controller.GetMfaSetup(
            new AdminAuthController.MfaSetupInitRequest(refreshedToken)));
        Assert.Equal(firstKey, GetString(second.Value!, "sharedKey"));
        Assert.Equal(firstUri, GetString(second.Value!, "authenticatorUri"));
        Assert.Equal(firstQr, GetString(second.Value!, "qrCodeDataUrl"));

        // Simulate browser refresh: empty body, HttpOnly cookie only
        var refreshCtx = new DefaultHttpContext { RequestServices = harness.Services };
        refreshCtx.Request.Headers.Cookie = cookiePair;
        harness.Controller.ControllerContext = new ControllerContext { HttpContext = refreshCtx };

        var restored = Assert.IsType<OkObjectResult>(await harness.Controller.GetMfaSetup(
            new AdminAuthController.MfaSetupInitRequest(null)));
        Assert.Equal(firstKey, GetString(restored.Value!, "sharedKey"));
        Assert.Equal(firstUri, GetString(restored.Value!, "authenticatorUri"));
        Assert.Equal(firstQr, GetString(restored.Value!, "qrCodeDataUrl"));
        Assert.False(harness.User.TwoFactorEnabled);
    }

    [Fact]
    public async Task ConfirmMfaSetup_and_VerifyMfa_use_real_identity_authenticator_token_provider_with_decoded_qr_secret()
    {
        var harness = CreateHarness(email: "mfa-real-totp@availync.local", isAdmin: true, twoFactorEnabled: false);

        var loginOk = Assert.IsType<OkObjectResult>(await harness.Controller.Login(
            new AdminAuthController.AdminLoginRequest("mfa-real-totp@availync.local", "StrongAdmin#123"),
            CancellationToken.None));
        var setupToken = GetString(loginOk.Value!, "setupToken");

        var setupOk = Assert.IsType<OkObjectResult>(await harness.Controller.GetMfaSetup(
            new AdminAuthController.MfaSetupInitRequest(setupToken)));
        var activeToken = GetOptionalString(setupOk.Value!, "setupToken") ?? setupToken;
        var qrDataUrl = GetString(setupOk.Value!, "qrCodeDataUrl");
        var decodedUri = DecodeQrFromPngBytes(Convert.FromBase64String(qrDataUrl["data:image/png;base64,".Length..]));
        var base32Secret = ParseQuery(new Uri(decodedUri).Query)["secret"];

        // Compute a genuine RFC 6238 SHA1 6-digit TOTP code from the decoded QR secret
        var validTotp = ComputeTotp(base32Secret, DateTimeOffset.UtcNow);
        var invalidTotp = validTotp == "000000" ? "111111" : "000000";

        // Invalid TOTP MUST fail and leave TwoFactorEnabled = false
        var badConfirm = await harness.Controller.ConfirmMfaSetup(
            new AdminAuthController.MfaConfirmRequest(invalidTotp, activeToken),
            CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(badConfirm);
        Assert.False(harness.User.TwoFactorEnabled);

        // Valid real TOTP MUST succeed with ASP.NET Core Identity AuthenticatorTokenProvider
        var okConfirm = Assert.IsType<OkObjectResult>(await harness.Controller.ConfirmMfaSetup(
            new AdminAuthController.MfaConfirmRequest(validTotp, activeToken),
            CancellationToken.None));
        Assert.Equal("authenticated", GetString(okConfirm.Value!, "status"));
        var recoveryCodes = GetStringArray(okConfirm.Value!, "recoveryCodes");
        Assert.Equal(10, recoveryCodes.Length);
        Assert.True(harness.User.TwoFactorEnabled);

        // Verify setup cookie is cleared on success
        var clearCookieHeader = harness.Controller.Response.Headers.SetCookie.ToString();
        Assert.Contains("availync.admin.mfa.setup=;", clearCookieHeader, StringComparison.OrdinalIgnoreCase);

        // Subsequent login requires MFA challenge (NOT QR setup again)
        var login2 = Assert.IsType<OkObjectResult>(await harness.Controller.Login(
            new AdminAuthController.AdminLoginRequest("mfa-real-totp@availync.local", "StrongAdmin#123"),
            CancellationToken.None));
        Assert.Equal("mfa_required", GetString(login2.Value!, "status"));
        harness.AuthService.TwoFactorPendingUserId = harness.User.Id;

        // Invalid TOTP rejected during VerifyMfa
        Assert.IsType<UnauthorizedObjectResult>(await harness.Controller.VerifyMfa(
            new AdminAuthController.MfaVerifyRequest(Code: invalidTotp),
            CancellationToken.None));

        // Real TOTP accepted during VerifyMfa
        var verifyOk = Assert.IsType<OkObjectResult>(await harness.Controller.VerifyMfa(
            new AdminAuthController.MfaVerifyRequest(Code: ComputeTotp(base32Secret, DateTimeOffset.UtcNow)),
            CancellationToken.None));
        Assert.Equal("authenticated", GetString(verifyOk.Value!, "status"));
    }

    [Fact]
    public async Task GetMfaSetup_returns_distinct_expired_error_for_expired_token_and_blocks_non_admin()
    {
        var harness = CreateHarness(email: "mfa-expired@availync.local", isAdmin: true, twoFactorEnabled: false);
        var protector = harness.DataProtection.CreateProtector(AuthConstants.MfaSetupPurpose).ToTimeLimitedDataProtector();
        var expiredToken = protector.Protect($"{harness.User.Id}|{harness.User.SecurityStamp}", DateTimeOffset.UtcNow.AddMinutes(-5));

        var expiredSetup = Assert.IsType<UnauthorizedObjectResult>(
            await harness.Controller.GetMfaSetup(new AdminAuthController.MfaSetupInitRequest(expiredToken)));
        Assert.Equal("setup_token_expired", GetString(expiredSetup.Value!, "error"));

        var expiredConfirm = Assert.IsType<UnauthorizedObjectResult>(
            await harness.Controller.ConfirmMfaSetup(new AdminAuthController.MfaConfirmRequest("123456", expiredToken), CancellationToken.None));
        Assert.Equal("setup_token_expired", GetString(expiredConfirm.Value!, "error"));
        Assert.False(harness.User.TwoFactorEnabled);

        var customerHarness = CreateHarness(email: "customer@availync.local", isAdmin: false, twoFactorEnabled: false);
        var forbidden = await customerHarness.Controller.Login(
            new AdminAuthController.AdminLoginRequest("customer@availync.local", "StrongAdmin#123"),
            CancellationToken.None);
        var obj = Assert.IsType<ObjectResult>(forbidden);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
    }

    private static string DecodeQrFromPngBytes(byte[] pngBytes)
    {
        using var bitmap = SKBitmap.Decode(pngBytes);
        Assert.NotNull(bitmap);
        var reader = new BarcodeReader
        {
            AutoRotate = true,
            Options = { PossibleFormats = [ZXing.BarcodeFormat.QR_CODE] }
        };
        var result = reader.Decode(bitmap);
        Assert.NotNull(result);
        return result.Text;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2)
                dict[Uri.UnescapeDataString(kv[0])] = Uri.UnescapeDataString(kv[1]);
        }
        return dict;
    }

    private static string ComputeTotp(string base32Secret, DateTimeOffset timestamp)
    {
        byte[] key = Base32Decode(base32Secret);
        long timestep = timestamp.ToUnixTimeSeconds() / 30;
        byte[] counter = BitConverter.GetBytes(timestep);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);

        using var hmac = new HMACSHA1(key);
        byte[] hash = hmac.ComputeHash(counter);
        int offset = hash[^1] & 0x0F;
        int binary = ((hash[offset] & 0x7F) << 24)
                   | ((hash[offset + 1] & 0xFF) << 16)
                   | ((hash[offset + 2] & 0xFF) << 8)
                   | (hash[offset + 3] & 0xFF);
        int otp = binary % 1_000_000;
        return otp.ToString("D6");
    }

    private static byte[] Base32Decode(string base32)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var clean = base32.TrimEnd('=').Replace(" ", string.Empty).ToUpperInvariant();
        var output = new List<byte>();
        int buffer = 0;
        int bitsLeft = 0;
        foreach (char c in clean)
        {
            int val = alphabet.IndexOf(c);
            if (val < 0) throw new FormatException($"Invalid base32 char: {c}");
            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                output.Add((byte)((buffer >> bitsLeft) & 0xFF));
            }
        }
        return output.ToArray();
    }

    private static string GetString(object obj, string prop) =>
        (string)obj.GetType().GetProperty(prop)!.GetValue(obj)!;

    private static string? GetOptionalString(object obj, string prop) =>
        (string?)obj.GetType().GetProperty(prop)?.GetValue(obj);

    private static string[] GetStringArray(object obj, string prop) =>
        (string[])obj.GetType().GetProperty(prop)!.GetValue(obj)!;

    private static Harness CreateHarness(string email, bool isAdmin, bool twoFactorEnabled)
    {
        var user = new ApplicationUser
        {
            Id = 9001,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            IsActive = true,
            TwoFactorEnabled = twoFactorEnabled,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            ConcurrencyStamp = Guid.NewGuid().ToString("N"),
            DisplayName = "MFA Test Admin"
        };

        var store = new InMemoryIdentityUserStore(user, isAdmin ? ["Admin"] : ["Customer"]);
        var authService = new FakeAuthService();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IAuthenticationService>(authService);
        services.AddSingleton<IUserStore<ApplicationUser>>(store);
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.Tokens.AuthenticatorTokenProvider = TokenOptions.DefaultAuthenticatorProvider;
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddTokenProvider<AuthenticatorTokenProvider<ApplicationUser>>(TokenOptions.DefaultAuthenticatorProvider);

        var sp = services.BuildServiceProvider();
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        // Hash password properly
        user.PasswordHash = userManager.PasswordHasher.HashPassword(user, "StrongAdmin#123");

        var dp = sp.GetRequiredService<IDataProtectionProvider>();
        var httpContext = new DefaultHttpContext { RequestServices = sp };
        var httpAccessor = new HttpContextAccessor { HttpContext = httpContext };
        var claimsFactory = new StubClaimsFactory(store);
        var signInManager = new SignInManager<ApplicationUser>(
            userManager,
            httpAccessor,
            claimsFactory,
            sp.GetRequiredService<IOptions<IdentityOptions>>(),
            NullLogger<SignInManager<ApplicationUser>>.Instance,
            new StubSchemeProvider(),
            new DefaultUserConfirmation<ApplicationUser>());

        var controller = new AdminAuthController(userManager, signInManager, dp, new NoOpAuditService())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        return new Harness(user, userManager, dp, authService, sp, controller);
    }

    private sealed record Harness(
        ApplicationUser User,
        UserManager<ApplicationUser> UserManager,
        IDataProtectionProvider DataProtection,
        FakeAuthService AuthService,
        ServiceProvider Services,
        AdminAuthController Controller);

    private sealed class NoOpAuditService : IAdminAuditService
    {
        public Task LogAsync(int adminUserId, string actionType, string entityType, int? entityId, string summary, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task RecordTermsAcceptanceAsync(int userId, string termsVersion, string source, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task<string?> GetLatestTermsVersionAsync(int userId, CancellationToken ct = default)
            => Task.FromResult<string?>(null);
    }

    private sealed class FakeAuthService : IAuthenticationService
    {
        public int? TwoFactorPendingUserId { get; set; }

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
        {
            if (scheme == IdentityConstants.TwoFactorUserIdScheme && TwoFactorPendingUserId.HasValue)
            {
                var identity = new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, TwoFactorPendingUserId.Value.ToString())],
                    scheme);
                return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), scheme)));
            }
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
        {
            if (scheme == IdentityConstants.TwoFactorUserIdScheme) TwoFactorPendingUserId = null;
            return Task.CompletedTask;
        }
    }

    private sealed class StubSchemeProvider : IAuthenticationSchemeProvider
    {
        public void AddScheme(AuthenticationScheme scheme) { }
        public Task<IEnumerable<AuthenticationScheme>> GetAllSchemesAsync() => Task.FromResult(Enumerable.Empty<AuthenticationScheme>());
        public Task<AuthenticationScheme?> GetDefaultAuthenticateSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultChallengeSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultForbidSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultSignInSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultSignOutSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<IEnumerable<AuthenticationScheme>> GetRequestHandlerSchemesAsync() => Task.FromResult(Enumerable.Empty<AuthenticationScheme>());
        public Task<AuthenticationScheme?> GetSchemeAsync(string name) => Task.FromResult<AuthenticationScheme?>(null);
        public void RemoveScheme(string name) { }
    }

    private sealed class StubClaimsFactory(InMemoryIdentityUserStore store)
        : IUserClaimsPrincipalFactory<ApplicationUser>
    {
        public async Task<ClaimsPrincipal> CreateAsync(ApplicationUser user)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new(ClaimTypes.Email, user.Email ?? string.Empty)
            };
            foreach (var role in await store.GetRolesAsync(user, CancellationToken.None))
                claims.Add(new Claim(ClaimTypes.Role, role));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, IdentityConstants.ApplicationScheme));
        }
    }

    private sealed class InMemoryIdentityUserStore(ApplicationUser user, IEnumerable<string> initialRoles) :
        IUserPasswordStore<ApplicationUser>,
        IUserEmailStore<ApplicationUser>,
        IUserRoleStore<ApplicationUser>,
        IUserTwoFactorStore<ApplicationUser>,
        IUserAuthenticatorKeyStore<ApplicationUser>,
        IUserTwoFactorRecoveryCodeStore<ApplicationUser>,
        IUserSecurityStampStore<ApplicationUser>,
        IUserLockoutStore<ApplicationUser>
    {
        private readonly HashSet<string> _roles = new(initialRoles, StringComparer.OrdinalIgnoreCase);
        private string? _authenticatorKey;
        private List<string> _recoveryCodes = [];

        public void Dispose() { }
        public Task<string> GetUserIdAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.Id.ToString());
        public Task<string?> GetUserNameAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.UserName);
        public Task SetUserNameAsync(ApplicationUser u, string? name, CancellationToken ct) { u.UserName = name; return Task.CompletedTask; }
        public Task<string?> GetNormalizedUserNameAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.NormalizedUserName);
        public Task SetNormalizedUserNameAsync(ApplicationUser u, string? name, CancellationToken ct) { u.NormalizedUserName = name; return Task.CompletedTask; }
        public Task<IdentityResult> CreateAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> UpdateAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> DeleteAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public Task<ApplicationUser?> FindByIdAsync(string userId, CancellationToken ct) =>
            Task.FromResult(userId == user.Id.ToString() ? user : null);
        public Task<ApplicationUser?> FindByNameAsync(string normalizedUserName, CancellationToken ct) =>
            Task.FromResult(string.Equals(normalizedUserName, user.NormalizedUserName, StringComparison.OrdinalIgnoreCase) ? user : null);

        public Task SetPasswordHashAsync(ApplicationUser u, string? hash, CancellationToken ct) { u.PasswordHash = hash; return Task.CompletedTask; }
        public Task<string?> GetPasswordHashAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.PasswordHash);
        public Task<bool> HasPasswordAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(!string.IsNullOrEmpty(u.PasswordHash));

        public Task SetEmailAsync(ApplicationUser u, string? email, CancellationToken ct) { u.Email = email; return Task.CompletedTask; }
        public Task<string?> GetEmailAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.Email);
        public Task<bool> GetEmailConfirmedAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.EmailConfirmed);
        public Task SetEmailConfirmedAsync(ApplicationUser u, bool confirmed, CancellationToken ct) { u.EmailConfirmed = confirmed; return Task.CompletedTask; }
        public Task<ApplicationUser?> FindByEmailAsync(string normalizedEmail, CancellationToken ct) =>
            Task.FromResult(string.Equals(normalizedEmail, user.NormalizedEmail, StringComparison.OrdinalIgnoreCase) ? user : null);
        public Task<string?> GetNormalizedEmailAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.NormalizedEmail);
        public Task SetNormalizedEmailAsync(ApplicationUser u, string? name, CancellationToken ct) { u.NormalizedEmail = name; return Task.CompletedTask; }

        public Task AddToRoleAsync(ApplicationUser u, string roleName, CancellationToken ct) { _roles.Add(roleName); return Task.CompletedTask; }
        public Task RemoveFromRoleAsync(ApplicationUser u, string roleName, CancellationToken ct) { _roles.Remove(roleName); return Task.CompletedTask; }
        public Task<IList<string>> GetRolesAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult<IList<string>>(_roles.ToList());
        public Task<bool> IsInRoleAsync(ApplicationUser u, string roleName, CancellationToken ct) => Task.FromResult(_roles.Contains(roleName));
        public Task<IList<ApplicationUser>> GetUsersInRoleAsync(string roleName, CancellationToken ct) =>
            Task.FromResult<IList<ApplicationUser>>(_roles.Contains(roleName) ? [user] : []);

        public Task SetTwoFactorEnabledAsync(ApplicationUser u, bool enabled, CancellationToken ct) { u.TwoFactorEnabled = enabled; return Task.CompletedTask; }
        public Task<bool> GetTwoFactorEnabledAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.TwoFactorEnabled);

        public Task SetAuthenticatorKeyAsync(ApplicationUser u, string key, CancellationToken ct) { _authenticatorKey = key; return Task.CompletedTask; }
        public Task<string?> GetAuthenticatorKeyAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(_authenticatorKey);

        public Task ReplaceCodesAsync(ApplicationUser u, IEnumerable<string> recoveryCodes, CancellationToken ct)
        {
            _recoveryCodes = recoveryCodes.ToList();
            return Task.CompletedTask;
        }
        public Task<bool> RedeemCodeAsync(ApplicationUser u, string code, CancellationToken ct) =>
            Task.FromResult(_recoveryCodes.Remove(code));
        public Task<int> CountCodesAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(_recoveryCodes.Count);

        public Task SetSecurityStampAsync(ApplicationUser u, string stamp, CancellationToken ct) { u.SecurityStamp = stamp; return Task.CompletedTask; }
        public Task<string?> GetSecurityStampAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.SecurityStamp);

        public Task<DateTimeOffset?> GetLockoutEndDateAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.LockoutEnd);
        public Task SetLockoutEndDateAsync(ApplicationUser u, DateTimeOffset? lockoutEnd, CancellationToken ct) { u.LockoutEnd = lockoutEnd; return Task.CompletedTask; }
        public Task<int> IncrementAccessFailedCountAsync(ApplicationUser u, CancellationToken ct) { u.AccessFailedCount++; return Task.FromResult(u.AccessFailedCount); }
        public Task ResetAccessFailedCountAsync(ApplicationUser u, CancellationToken ct) { u.AccessFailedCount = 0; return Task.CompletedTask; }
        public Task<int> GetAccessFailedCountAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.AccessFailedCount);
        public Task<bool> GetLockoutEnabledAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.LockoutEnabled);
        public Task SetLockoutEnabledAsync(ApplicationUser u, bool enabled, CancellationToken ct) { u.LockoutEnabled = enabled; return Task.CompletedTask; }
    }
}
