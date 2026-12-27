using System.Security.Claims;
using Availync.Api.Auth;
using Availync.Data;
using Availync.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Availync.Tests.Auth;

public sealed class AuthAndAdminSecurityTests
{
    [Fact]
    public async Task GoogleCallback_without_explicit_terms_acceptance_redirects_with_terms_required()
    {
        var userManager = new TestUserManager();
        var authService = new FakeAuthService
        {
            ExternalAuthenticateResult = BuildExternalAuthenticateResult(
                email: "newuser@gmail.com",
                termsAccepted: false,
                returnOrigin: "http://localhost:5173")
        };
        var signInManager = new TestSignInManager(userManager, authService);
        var controller = BuildAuthController(userManager, signInManager, authService);

        var result = await controller.GoogleCallback();

        var redirect = Assert.IsType<RedirectResult>(result);
        Assert.Equal("http://localhost:5173/auth/callback?status=terms_required", redirect.Url);
        Assert.Null(userManager.CreatedUser);
    }

    [Fact]
    public void StartGoogleLogin_defaults_acceptTerms_to_false_and_validates_origin()
    {
        var userManager = new TestUserManager();
        var authService = new FakeAuthService();
        var signInManager = new TestSignInManager(userManager, authService);
        var controller = BuildAuthController(userManager, signInManager, authService);

        var badOrigin = controller.StartGoogleLogin("https://evil.example.com");
        Assert.IsType<BadRequestObjectResult>(badOrigin);

        var challenge = Assert.IsType<ChallengeResult>(controller.StartGoogleLogin("http://localhost:5173"));
        Assert.Equal("false", challenge.Properties?.Items["availync:terms-accepted"]);
    }

    [Fact]
    public void StartGoogleLogin_normalizes_www_of_allowed_origin_to_canonical_apex_and_rejects_untrusted()
    {
        var userManager = new TestUserManager();
        var authService = new FakeAuthService();
        var signInManager = new TestSignInManager(userManager, authService);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:Google:ClientId"] = "test-client-id",
                ["Authentication:Google:ClientSecret"] = "test-client-secret",
                ["Frontend:BaseUrl"] = "https://availync.app",
                ["Frontend:AllowedOrigins:0"] = "https://availync.app"
            })
            .Build();
        var controller = BuildAuthController(userManager, signInManager, authService, config, Environments.Production);

        var wwwChallenge = Assert.IsType<ChallengeResult>(controller.StartGoogleLogin("https://www.availync.app", acceptTerms: true, termsVersion: AuthConstants.CurrentTermsVersion));
        Assert.Equal("https://availync.app", wwwChallenge.Properties?.Items["availync:return-origin"]);
        Assert.Equal("true", wwwChallenge.Properties?.Items["availync:terms-accepted"]);

        Assert.IsType<BadRequestObjectResult>(controller.StartGoogleLogin("https://www.evil.example.com", acceptTerms: true));
        Assert.IsType<BadRequestObjectResult>(controller.StartGoogleLogin("https://availync.app.evil.com", acceptTerms: true));
    }

    [Fact]
    public async Task GoogleCallback_links_verified_google_identity_to_confirmed_existing_email_user_without_duplicates()
    {
        var existing = MakeUser(25, "existing@gmail.com", isActive: true, emailConfirmed: true);
        existing.TermsAcceptedAtUtc = DateTime.UtcNow;
        var userManager = new TestUserManager(existing, "Customer");
        var authService = new FakeAuthService
        {
            ExternalAuthenticateResult = BuildExternalAuthenticateResult(
                email: "existing@gmail.com",
                termsAccepted: true,
                returnOrigin: "http://localhost:5173")
        };
        var signInManager = new TestSignInManager(userManager, authService);
        var controller = BuildAuthController(userManager, signInManager, authService);

        var result = await controller.GoogleCallback();

        var redirect = Assert.IsType<RedirectResult>(result);
        Assert.Equal("http://localhost:5173/auth/callback?status=success", redirect.Url);
        Assert.Null(userManager.CreatedUser);
        Assert.Single(userManager.AddedLogins);
        Assert.NotNull(authService.LastSignedInPrincipal);
    }

    [Fact]
    public async Task GoogleCallback_resolves_unverified_pending_account_safely_without_otp_and_strips_unverified_password()
    {
        var unverified = MakeUser(26, "pending@gmail.com", isActive: true, emailConfirmed: false);
        unverified.PasswordHash = "AQAAAA_unverified_hash";
        var userManager = new TestUserManager(unverified, "Customer");
        var authService = new FakeAuthService
        {
            ExternalAuthenticateResult = BuildExternalAuthenticateResult(
                email: "pending@gmail.com",
                termsAccepted: true,
                returnOrigin: "http://localhost:5173")
        };
        var signInManager = new TestSignInManager(userManager, authService);
        var controller = BuildAuthController(userManager, signInManager, authService);

        var result = await controller.GoogleCallback();

        var redirect = Assert.IsType<RedirectResult>(result);
        Assert.Equal("http://localhost:5173/auth/callback?status=success", redirect.Url);
        Assert.True(unverified.EmailConfirmed);
        Assert.Null(unverified.PasswordHash);
        Assert.Single(userManager.AddedLogins);
        Assert.NotNull(authService.LastSignedInPrincipal);
    }

    [Fact]
    public async Task GoogleCallback_rejects_locked_out_linked_user()
    {
        var linked = MakeUser(27, "locked@gmail.com", isActive: true, emailConfirmed: true);
        linked.TermsAcceptedAtUtc = DateTime.UtcNow;
        var userManager = new TestUserManager(linked, "Customer") { LinkedUser = linked, LockoutUsers = { linked.Id } };
        var authService = new FakeAuthService
        {
            ExternalAuthenticateResult = BuildExternalAuthenticateResult(
                email: "locked@gmail.com",
                termsAccepted: true,
                returnOrigin: "http://localhost:5173")
        };
        var signInManager = new TestSignInManager(userManager, authService);
        var controller = BuildAuthController(userManager, signInManager, authService);

        var result = await controller.GoogleCallback();

        var redirect = Assert.IsType<RedirectResult>(result);
        Assert.Equal("http://localhost:5173/auth/callback?status=account_locked", redirect.Url);
        Assert.Null(authService.LastSignedInPrincipal);
    }

    [Fact]
    public async Task Normal_login_blocks_admin_accounts_from_ordinary_customer_endpoint()
    {
        var admin = MakeUser(10, "admin@availync.pk", isActive: true, emailConfirmed: true);
        var userManager = new TestUserManager(admin, "Admin");
        var authService = new FakeAuthService();
        var signInManager = new TestSignInManager(userManager, authService);
        var controller = BuildAuthController(userManager, signInManager, authService);

        var wrongResult = await controller.Login(new AuthController.LoginRequest("admin@availync.pk", "WrongPass#999"));
        var wrongStatus = Assert.IsType<UnauthorizedObjectResult>(wrongResult);
        Assert.DoesNotContain("admin_portal_required", wrongStatus.Value?.ToString() ?? string.Empty);

        var result = await controller.Login(new AuthController.LoginRequest("admin@availync.pk", "StrongPass#123"));

        var status = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, status.StatusCode);
    }

    [Fact]
    public async Task AdminLogin_rejects_ordinary_customer_and_provider_with_403_and_logs_audit()
    {
        var customer = MakeUser(11, "customer@availync.pk", isActive: true, emailConfirmed: true);
        var userManager = new TestUserManager(customer, "Customer", "Provider");
        var authService = new FakeAuthService();
        var signInManager = new TestSignInManager(userManager, authService) { PasswordCheckSucceeded = true };
        var audit = new FakeAdminAuditService();
        var controller = BuildAdminAuthController(userManager, signInManager, authService, audit);

        var result = await controller.Login(
            new AdminAuthController.AdminLoginRequest("customer@availync.pk", "StrongPass#123"),
            CancellationToken.None);

        var status = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, status.StatusCode);
        Assert.Contains(audit.Events, e => e.Action == "AdminLoginRejected" && e.EntityId == 11);
    }

    [Fact]
    public async Task AdminMfa_full_enrollment_and_single_use_recovery_code_lifecycle()
    {
        var admin = MakeUser(1, "admin@availync.pk", isActive: true, emailConfirmed: true, twoFactorEnabled: false);
        var userManager = new TestUserManager(admin, "Admin") { ValidTotpCode = "123456" };
        var authService = new FakeAuthService();
        var signInManager = new TestSignInManager(userManager, authService) { PasswordCheckSucceeded = true };
        var audit = new FakeAdminAuditService();
        var controller = BuildAdminAuthController(userManager, signInManager, authService, audit);

        // Step 1: Login before MFA enrolled -> mfa_setup_required + setupToken
        var loginRes = await controller.Login(
            new AdminAuthController.AdminLoginRequest("admin@availync.pk", "AdminSecret#123"),
            CancellationToken.None);
        var loginOk = Assert.IsType<OkObjectResult>(loginRes);
        var setupToken = ExtractStringProperty(loginOk.Value!, "setupToken");
        Assert.False(string.IsNullOrWhiteSpace(setupToken));

        // Step 2: Fetch setup key/uri using setupToken
        var setupInit = await controller.GetMfaSetup(new AdminAuthController.MfaSetupInitRequest(setupToken));
        var setupOk = Assert.IsType<OkObjectResult>(setupInit);
        var uri = ExtractStringProperty(setupOk.Value!, "authenticatorUri");
        var qrDataUrl = ExtractStringProperty(setupOk.Value!, "qrCodeDataUrl");
        var sharedKey = ExtractStringProperty(setupOk.Value!, "sharedKey");
        Assert.Contains("otpauth://totp/Availync:", uri);
        Assert.Contains("issuer=Availync", uri);
        Assert.Contains("algorithm=SHA1", uri);
        Assert.Contains("digits=6", uri);
        Assert.Contains("period=30", uri);
        Assert.StartsWith("data:image/png;base64,", qrDataUrl);
        Assert.Equal("Availync", ExtractStringProperty(setupOk.Value!, "issuer"));
        Assert.Equal("admin@availync.pk", ExtractStringProperty(setupOk.Value!, "accountEmail"));
        Assert.False(string.IsNullOrWhiteSpace(sharedKey));

        // Step 2b: Calling GetMfaSetup again preserves the existing key (no unnecessary rotation)
        var setupInitAgain = await controller.GetMfaSetup(new AdminAuthController.MfaSetupInitRequest(setupToken));
        var setupAgainOk = Assert.IsType<OkObjectResult>(setupInitAgain);
        Assert.Equal(sharedKey, ExtractStringProperty(setupAgainOk.Value!, "sharedKey"));

        // Step 2c: Invalid TOTP during enrollment does NOT enable TwoFactorEnabled
        var badConfirm = await controller.ConfirmMfaSetup(
            new AdminAuthController.MfaConfirmRequest("999999", setupToken),
            CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(badConfirm);
        Assert.False(admin.TwoFactorEnabled);

        // Step 3: Invalid setupToken rejected
        var invalidSetup = await controller.GetMfaSetup(new AdminAuthController.MfaSetupInitRequest("tampered-token"));
        Assert.IsType<UnauthorizedObjectResult>(invalidSetup);

        // Step 4: Confirm TOTP enrollment -> enables 2FA, returns 10 recovery codes, issues amr=mfa session
        var confirmRes = await controller.ConfirmMfaSetup(
            new AdminAuthController.MfaConfirmRequest("123456", setupToken),
            CancellationToken.None);
        var confirmOk = Assert.IsType<OkObjectResult>(confirmRes);
        var recoveryCodes = ExtractStringArrayProperty(confirmOk.Value!, "recoveryCodes");
        Assert.Equal(10, recoveryCodes.Length);
        Assert.True(admin.TwoFactorEnabled);
        Assert.NotNull(authService.LastSignedInPrincipal);
        Assert.True(authService.LastSignedInPrincipal!.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue));

        // Step 5: Subsequent login requires MFA challenge cookie
        var login2 = await controller.Login(
            new AdminAuthController.AdminLoginRequest("admin@availync.pk", "AdminSecret#123"),
            CancellationToken.None);
        var login2Ok = Assert.IsType<OkObjectResult>(login2);
        Assert.Equal("mfa_required", ExtractStringProperty(login2Ok.Value!, "status"));
        authService.TwoFactorPendingUserId = admin.Id;

        // Invalid TOTP fails with 401
        var badVerify = await controller.VerifyMfa(
            new AdminAuthController.MfaVerifyRequest(Code: "000000"),
            CancellationToken.None);
        Assert.IsType<UnauthorizedObjectResult>(badVerify);

        // Valid single-use recovery code works once, then fails on reuse
        var recovery = recoveryCodes[0];
        var okVerify = await controller.VerifyMfa(
            new AdminAuthController.MfaVerifyRequest(RecoveryCode: recovery),
            CancellationToken.None);
        Assert.IsType<OkObjectResult>(okVerify);

        authService.TwoFactorPendingUserId = admin.Id;
        var reuseVerify = await controller.VerifyMfa(
            new AdminAuthController.MfaVerifyRequest(RecoveryCode: recovery),
            CancellationToken.None);
        Assert.IsType<UnauthorizedObjectResult>(reuseVerify);

        // Step 6: Already-enrolled admin CANNOT use GetMfaSetup with old setupToken
        var postEnrollSetup = await controller.GetMfaSetup(new AdminAuthController.MfaSetupInitRequest(setupToken));
        Assert.IsType<UnauthorizedObjectResult>(postEnrollSetup);

        // Step 7: Authenticated MFA-verified admin can regenerate recovery codes and re-enroll
        controller.ControllerContext.HttpContext.User = authService.LastSignedInPrincipal!;
        var regenBad = await controller.RegenerateRecoveryCodes(
            new AdminAuthController.MfaRegenerateRequest("000000"),
            CancellationToken.None);
        Assert.IsType<UnauthorizedObjectResult>(regenBad);

        var regenOk = Assert.IsType<OkObjectResult>(await controller.RegenerateRecoveryCodes(
            new AdminAuthController.MfaRegenerateRequest("123456"),
            CancellationToken.None));
        var newCodes = ExtractStringArrayProperty(regenOk.Value!, "recoveryCodes");
        Assert.Equal(10, newCodes.Length);

        var reenrollRes = Assert.IsType<OkObjectResult>(await controller.StartMfaReenroll(
            new AdminAuthController.MfaReenrollStartRequest("AdminSecret#123"),
            CancellationToken.None));
        Assert.Equal("mfa_setup_required", ExtractStringProperty(reenrollRes.Value!, "status"));
        Assert.False(admin.TwoFactorEnabled);
        Assert.True(await userManager.IsInRoleAsync(admin, "Admin"));
    }

    [Fact]
    public async Task AdminMfa_unauthorized_reset_and_regen_are_rejected()
    {
        var admin = MakeUser(2, "admin@availync.pk", isActive: true, emailConfirmed: true, twoFactorEnabled: true);
        var userManager = new TestUserManager(admin, "Admin") { ValidTotpCode = "123456" };
        var authService = new FakeAuthService();
        var signInManager = new TestSignInManager(userManager, authService) { PasswordCheckSucceeded = true };
        var audit = new FakeAdminAuditService();
        var controller = BuildAdminAuthController(userManager, signInManager, authService, audit);

        // Unauthenticated requests rejected
        Assert.IsType<UnauthorizedObjectResult>(await controller.RegenerateRecoveryCodes(
            new AdminAuthController.MfaRegenerateRequest("123456"), CancellationToken.None));
        Assert.IsType<UnauthorizedObjectResult>(await controller.StartMfaReenroll(
            new AdminAuthController.MfaReenrollStartRequest("AdminSecret#123"), CancellationToken.None));
        Assert.IsType<UnauthorizedObjectResult>(await controller.GetMfaSetup(
            new AdminAuthController.MfaSetupInitRequest(null)));
        Assert.True(admin.TwoFactorEnabled);
    }

    [Fact]
    public async Task AdminMfa_expired_setup_token_and_non_admin_user_are_rejected()
    {
        var admin = MakeUser(3, "uzairumar.1029@gmail.com", isActive: true, emailConfirmed: true, twoFactorEnabled: false);
        var userManager = new TestUserManager(admin, "Admin") { ValidTotpCode = "123456" };
        var authService = new FakeAuthService();
        var signInManager = new TestSignInManager(userManager, authService) { PasswordCheckSucceeded = true };
        var audit = new FakeAdminAuditService();
        var controller = BuildAdminAuthController(userManager, signInManager, authService, audit);

        // Generate a setupToken with an already-expired lifetime using a separate protector
        var services = new ServiceCollection();
        services.AddDataProtection();
        var dp = services.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>();
        var protector = dp.CreateProtector(AuthConstants.MfaSetupPurpose).ToTimeLimitedDataProtector();
        var expiredToken = protector.Protect($"{admin.Id}|{admin.SecurityStamp}", DateTimeOffset.UtcNow.AddMinutes(-1));

        Assert.IsType<UnauthorizedObjectResult>(await controller.GetMfaSetup(new AdminAuthController.MfaSetupInitRequest(expiredToken)));
        Assert.IsType<UnauthorizedObjectResult>(await controller.ConfirmMfaSetup(new AdminAuthController.MfaConfirmRequest("123456", expiredToken), CancellationToken.None));
        Assert.False(admin.TwoFactorEnabled);

        // Non-admin authenticated user cannot access admin MFA setup, confirm, regen, or reenroll endpoints
        var customer = MakeUser(44, "customer@availync.pk", isActive: true, emailConfirmed: true, twoFactorEnabled: false);
        var custManager = new TestUserManager(customer, "Customer");
        var custController = BuildAdminAuthController(custManager, new TestSignInManager(custManager, authService), authService, audit);
        custController.ControllerContext.HttpContext.User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, customer.Id.ToString())], IdentityConstants.ApplicationScheme));

        Assert.IsType<UnauthorizedObjectResult>(await custController.GetMfaSetup(new AdminAuthController.MfaSetupInitRequest(null)));
        Assert.IsType<UnauthorizedObjectResult>(await custController.ConfirmMfaSetup(new AdminAuthController.MfaConfirmRequest("123456", null), CancellationToken.None));
        Assert.IsType<UnauthorizedObjectResult>(await custController.RegenerateRecoveryCodes(new AdminAuthController.MfaRegenerateRequest("123456"), CancellationToken.None));
        Assert.IsType<UnauthorizedObjectResult>(await custController.StartMfaReenroll(new AdminAuthController.MfaReenrollStartRequest("Pass#1234"), CancellationToken.None));
    }

    [Fact]
    public async Task AdminMfa_preserves_preexisting_key_when_enrollment_not_yet_completed()
    {
        var admin = MakeUser(4, "uzairumar.1029@gmail.com", isActive: true, emailConfirmed: true, twoFactorEnabled: false);
        var userManager = new TestUserManager(admin, "Admin") { ValidTotpCode = "123456" };
        // Simulate an authenticator key already generated during provisioning before QR scan
        await userManager.ResetAuthenticatorKeyAsync(admin);
        var originalKey = await userManager.GetAuthenticatorKeyAsync(admin);

        var authService = new FakeAuthService();
        var signInManager = new TestSignInManager(userManager, authService) { PasswordCheckSucceeded = true };
        var controller = BuildAdminAuthController(userManager, signInManager, authService, new FakeAdminAuditService());

        var loginOk = Assert.IsType<OkObjectResult>(await controller.Login(
            new AdminAuthController.AdminLoginRequest("uzairumar.1029@gmail.com", "AdminSecret#123"), CancellationToken.None));
        Assert.Equal("mfa_setup_required", ExtractStringProperty(loginOk.Value!, "status"));
        var setupToken = ExtractStringProperty(loginOk.Value!, "setupToken");

        var setupOk = Assert.IsType<OkObjectResult>(await controller.GetMfaSetup(new AdminAuthController.MfaSetupInitRequest(setupToken)));
        var uri = ExtractStringProperty(setupOk.Value!, "authenticatorUri");
        Assert.Contains($"secret={originalKey}", uri);
        Assert.Equal(originalKey, await userManager.GetAuthenticatorKeyAsync(admin));
    }

    [Fact]
    public async Task LiveAdminHandler_requires_role_twoFactorEnabled_and_amr_mfa_claim()
    {
        var admin = MakeUser(5, "admin@availync.pk", isActive: true, emailConfirmed: true, twoFactorEnabled: true);
        var userManager = new TestUserManager(admin, "Admin");
        var handler = new LiveAdminHandler(userManager);
        var req = new LiveAdminRequirement();

        var withoutMfaClaim = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "5")], "Identity.Application"));
        var ctx1 = new AuthorizationHandlerContext([req], withoutMfaClaim, null);
        await handler.HandleAsync(ctx1);
        Assert.False(ctx1.HasSucceeded);

        var withMfaClaim = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "5"),
                new Claim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue)
            ],
            "Identity.Application"));
        var ctx2 = new AuthorizationHandlerContext([req], withMfaClaim, null);
        await handler.HandleAsync(ctx2);
        Assert.True(ctx2.HasSucceeded);
    }

    [Fact]
    public async Task ProviderOnboardingHandler_allows_draft_profile_while_ActiveProviderHandler_denies_draft()
    {
        var user = MakeUser(21, "provider@availync.pk", isActive: true, emailConfirmed: true);
        var userManager = new TestUserManager(user, "Customer", "Provider");
        var profiles = new FakeProviderProfileRepo { IsActive = false, HasNonSuspended = true };

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "21")], "Identity.Application"));

        var onboardingHandler = new ProviderOnboardingHandler(profiles, userManager);
        var onboardingReq = new ProviderOnboardingRequirement();
        var ctxOnboarding = new AuthorizationHandlerContext([onboardingReq], principal, null);
        await onboardingHandler.HandleAsync(ctxOnboarding);
        Assert.True(ctxOnboarding.HasSucceeded);

        var activeHandler = new ActiveProviderHandler(profiles, userManager);
        var activeReq = new ActiveProviderRequirement();
        var ctxActive = new AuthorizationHandlerContext([activeReq], principal, null);
        await activeHandler.HandleAsync(ctxActive);
        Assert.False(ctxActive.HasSucceeded);

        // Suspended provider fails both
        profiles.HasNonSuspended = false;
        var ctxSuspended = new AuthorizationHandlerContext([onboardingReq], principal, null);
        await onboardingHandler.HandleAsync(ctxSuspended);
        Assert.False(ctxSuspended.HasSucceeded);
    }

    [Fact]
    public async Task AdminSeedHostedService_never_elevates_existing_non_admin_and_skips_when_disabled()
    {
        var existingCustomer = MakeUser(30, "seed@availync.pk", isActive: true, emailConfirmed: true);
        var userManager = new TestUserManager(existingCustomer, "Customer");
        var roleManager = new FakeRoleManager();

        var services = new ServiceCollection();
        services.AddSingleton<UserManager<ApplicationUser>>(userManager);
        services.AddSingleton<RoleManager<ApplicationRole>>(roleManager);
        await using var sp = services.BuildServiceProvider();
        var scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();

        // Disabled by default -> zero role writes
        var disabledConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminSeed:EnableStartupProvisioning"] = "false",
                ["AdminSeed:Email"] = "seed@availync.pk",
                ["AdminSeed:InitialPassword"] = "AdminSecret#123"
            })
            .Build();
        var svcDisabled = new AdminSeedHostedService(scopeFactory, disabledConfig, NullLogger<AdminSeedHostedService>.Instance);
        await svcDisabled.StartAsync(CancellationToken.None);
        Assert.Empty(roleManager.CreatedRoles);

        // Enabled -> never auto-elevates existing non-admin email
        var enabledConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminSeed:EnableStartupProvisioning"] = "true",
                ["AdminSeed:Email"] = "seed@availync.pk",
                ["AdminSeed:InitialPassword"] = "AdminSecret#123"
            })
            .Build();
        var svcEnabled = new AdminSeedHostedService(scopeFactory, enabledConfig, NullLogger<AdminSeedHostedService>.Instance);
        await svcEnabled.StartAsync(CancellationToken.None);
        Assert.False(await userManager.IsInRoleAsync(existingCustomer, "Admin"));
    }

    private static ApplicationUser MakeUser(
        int id,
        string email,
        bool isActive,
        bool emailConfirmed,
        bool twoFactorEnabled = false)
    {
        return new ApplicationUser
        {
            Id = id,
            UserName = email,
            Email = email,
            DisplayName = email.Split('@')[0],
            IsActive = isActive,
            EmailConfirmed = emailConfirmed,
            TwoFactorEnabled = twoFactorEnabled,
            SecurityStamp = $"stamp-{id}"
        };
    }

    private static AuthController BuildAuthController(
        TestUserManager userManager,
        TestSignInManager signInManager,
        FakeAuthService authService,
        IConfiguration? configOverride = null,
        string? environmentName = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAuthenticationService>(authService);
        var sp = services.BuildServiceProvider();

        var config = configOverride ?? new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:Google:ClientId"] = "test-client-id",
                ["Authentication:Google:ClientSecret"] = "test-client-secret",
                ["Frontend:BaseUrl"] = "http://localhost:5173"
            })
            .Build();

        var httpContext = new DefaultHttpContext { RequestServices = sp };
        httpContext.Request.Scheme = "http";
        httpContext.Request.Host = new HostString("localhost", 5002);
        var actionContext = new ActionContext(httpContext, new Microsoft.AspNetCore.Routing.RouteData(), new Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor());

        return new AuthController(
            userManager,
            signInManager,
            new FakeProviderProfileRepo(),
            config,
            new SimpleHostEnv(environmentName ?? Environments.Development),
            new FakeAdminAuditService())
        {
            ControllerContext = new ControllerContext(actionContext),
            Url = new FakeUrlHelper(actionContext)
        };
    }

    private static AdminAuthController BuildAdminAuthController(
        TestUserManager userManager,
        TestSignInManager signInManager,
        FakeAuthService authService,
        FakeAdminAuditService audit)
    {
        var services = new ServiceCollection();
        services.AddDataProtection();
        services.AddSingleton<IAuthenticationService>(authService);
        var sp = services.BuildServiceProvider();

        return new AdminAuthController(
            userManager,
            signInManager,
            sp.GetRequiredService<IDataProtectionProvider>(),
            audit)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { RequestServices = sp }
            }
        };
    }

    private static AuthenticateResult BuildExternalAuthenticateResult(string email, bool termsAccepted, string returnOrigin)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "google-sub-1"),
                new Claim(ClaimTypes.Email, email),
                new Claim("google_email_verified", "true")
            ],
            "Google");
        var props = new AuthenticationProperties();
        props.Items["availync:terms-accepted"] = termsAccepted ? "true" : "false";
        props.Items["availync:terms-version"] = AuthConstants.CurrentTermsVersion;
        props.Items["availync:return-origin"] = returnOrigin;
        props.StoreTokens([]);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), props, IdentityConstants.ExternalScheme));
    }

    private static string ExtractStringProperty(object obj, string name) =>
        obj.GetType().GetProperty(name)?.GetValue(obj)?.ToString() ?? string.Empty;

    private static string[] ExtractStringArrayProperty(object obj, string name) =>
        obj.GetType().GetProperty(name)?.GetValue(obj) as string[] ?? [];

    private sealed class SimpleHostEnv(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Availync.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FakeProviderProfileRepo : IProviderProfileRepository
    {
        public bool IsActive { get; set; }
        public bool HasProfile { get; set; } = true;
        public bool HasNonSuspended { get; set; } = true;
        public Task<bool> IsActiveProviderAsync(int userId, CancellationToken cancellationToken = default) => Task.FromResult(IsActive);
        public Task<bool> HasProviderProfileAsync(int userId, CancellationToken cancellationToken = default) => Task.FromResult(HasProfile);
        public Task<bool> HasNonSuspendedProviderProfileAsync(int userId, CancellationToken cancellationToken = default) => Task.FromResult(HasNonSuspended);
    }

    private sealed class FakeAdminAuditService : IAdminAuditService
    {
        public List<(int Actor, string Action, string Entity, int? EntityId, string Summary)> Events { get; } = [];
        public Task LogAsync(int adminUserId, string actionType, string entityType, int? entityId, string summary, CancellationToken ct = default)
        {
            Events.Add((adminUserId, actionType, entityType, entityId, summary));
            return Task.CompletedTask;
        }
        public Task RecordTermsAcceptanceAsync(int userId, string termsVersion, string source, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string?> GetLatestTermsVersionAsync(int userId, CancellationToken ct = default) => Task.FromResult<string?>(AuthConstants.CurrentTermsVersion);
    }

    private sealed class FakeAuthService : IAuthenticationService
    {
        public AuthenticateResult ExternalAuthenticateResult { get; set; } = AuthenticateResult.NoResult();
        public int? TwoFactorPendingUserId { get; set; }
        public ClaimsPrincipal? LastSignedInPrincipal { get; private set; }

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
        {
            if (scheme == IdentityConstants.ExternalScheme)
                return Task.FromResult(ExternalAuthenticateResult);
            if (scheme == IdentityConstants.TwoFactorUserIdScheme && TwoFactorPendingUserId.HasValue)
            {
                var p = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, TwoFactorPendingUserId.Value.ToString())], scheme));
                return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(p, scheme)));
            }
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            LastSignedInPrincipal = principal;
            return Task.CompletedTask;
        }
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
        {
            if (scheme == IdentityConstants.TwoFactorUserIdScheme)
                TwoFactorPendingUserId = null;
            return Task.CompletedTask;
        }
    }

    private sealed class TestUserManager(ApplicationUser? initialUser = null, params string[] initialRoles)
        : UserManager<ApplicationUser>(
            new NullStore(),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            new PasswordHasher<ApplicationUser>(),
            [],
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<UserManager<ApplicationUser>>.Instance)
    {
        private readonly List<ApplicationUser> _users = initialUser is not null ? [initialUser] : [];
        private readonly Dictionary<int, List<string>> _rolesByUser = initialUser is not null
            ? new() { [initialUser.Id] = initialRoles.ToList() }
            : [];
        private readonly HashSet<string> _recoveryCodes = [];
        private string? _authKey;
        public ApplicationUser? CreatedUser { get; private set; }
        public ApplicationUser? LinkedUser { get; set; }
        public HashSet<int> LockoutUsers { get; } = [];
        public HashSet<int> RemovedPasswordUsers { get; } = [];
        public List<UserLoginInfo> AddedLogins { get; } = [];
        public string ValidTotpCode { get; set; } = "123456";

        public override Task<ApplicationUser?> FindByEmailAsync(string email) =>
            Task.FromResult(_users.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)));

        public override Task<ApplicationUser?> FindByIdAsync(string userId) =>
            Task.FromResult(_users.FirstOrDefault(u => u.Id.ToString() == userId));

        public override Task<ApplicationUser?> FindByLoginAsync(string loginProvider, string providerKey) =>
            Task.FromResult(LinkedUser);

        public override Task<IList<UserLoginInfo>> GetLoginsAsync(ApplicationUser user) =>
            Task.FromResult<IList<UserLoginInfo>>(AddedLogins.ToList());

        public override Task<IdentityResult> AddLoginAsync(ApplicationUser user, UserLoginInfo login)
        {
            AddedLogins.Add(login);
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<IdentityResult> CreateAsync(ApplicationUser user)
        {
            CreatedUser = user;
            _users.Add(user);
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<bool> CheckPasswordAsync(ApplicationUser user, string password) =>
            Task.FromResult(!RemovedPasswordUsers.Contains(user.Id) && string.Equals(password, "StrongPass#123", StringComparison.Ordinal));

        public override Task<bool> HasPasswordAsync(ApplicationUser user) =>
            Task.FromResult(!RemovedPasswordUsers.Contains(user.Id) && !string.IsNullOrEmpty(user.PasswordHash));

        public override Task<IdentityResult> RemovePasswordAsync(ApplicationUser user)
        {
            RemovedPasswordUsers.Add(user.Id);
            user.PasswordHash = null;
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<IdentityResult> UpdateAsync(ApplicationUser user) =>
            Task.FromResult(IdentityResult.Success);

        public override Task<bool> IsInRoleAsync(ApplicationUser user, string role) =>
            Task.FromResult(_rolesByUser.TryGetValue(user.Id, out var roles) &&
                            roles.Any(r => string.Equals(r, role, StringComparison.OrdinalIgnoreCase)));

        public override Task<IList<string>> GetRolesAsync(ApplicationUser user) =>
            Task.FromResult<IList<string>>(_rolesByUser.TryGetValue(user.Id, out var roles) ? roles.ToList() : []);

        public override Task<bool> GetTwoFactorEnabledAsync(ApplicationUser user) =>
            Task.FromResult(user.TwoFactorEnabled);

        public override Task<IdentityResult> SetTwoFactorEnabledAsync(ApplicationUser user, bool enabled)
        {
            user.TwoFactorEnabled = enabled;
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<string?> GetAuthenticatorKeyAsync(ApplicationUser user) =>
            Task.FromResult(_authKey);

        public override Task<IdentityResult> ResetAuthenticatorKeyAsync(ApplicationUser user)
        {
            _authKey = "JBSWY3DPEHPK3PXP";
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<bool> VerifyTwoFactorTokenAsync(ApplicationUser user, string tokenProvider, string token) =>
            Task.FromResult(token == ValidTotpCode);

        public override Task<IEnumerable<string>?> GenerateNewTwoFactorRecoveryCodesAsync(ApplicationUser user, int number)
        {
            _recoveryCodes.Clear();
            for (int i = 0; i < number; i++) _recoveryCodes.Add($"REC-{i:D2}");
            return Task.FromResult<IEnumerable<string>?>(_recoveryCodes.ToArray());
        }

        public override Task<IdentityResult> RedeemTwoFactorRecoveryCodeAsync(ApplicationUser user, string code)
        {
            if (_recoveryCodes.Remove(code))
                return Task.FromResult(IdentityResult.Success);
            return Task.FromResult(IdentityResult.Failed(new IdentityError { Description = "Invalid recovery code." }));
        }

        public override Task<bool> IsLockedOutAsync(ApplicationUser user) => Task.FromResult(LockoutUsers.Contains(user.Id));
        public override Task<IdentityResult> AccessFailedAsync(ApplicationUser user)
        {
            user.AccessFailedCount++;
            return Task.FromResult(IdentityResult.Success);
        }
        public override Task<IdentityResult> ResetAccessFailedCountAsync(ApplicationUser user)
        {
            user.AccessFailedCount = 0;
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<IdentityResult> UpdateSecurityStampAsync(ApplicationUser user)
        {
            user.SecurityStamp = $"stamp-{user.Id}-{Guid.NewGuid():N}";
            return Task.FromResult(IdentityResult.Success);
        }
    }

    private sealed class TestSignInManager(UserManager<ApplicationUser> userManager, FakeAuthService authService)
        : SignInManager<ApplicationUser>(
            userManager,
            new HttpContextAccessor(),
            new StubClaimsFactory(userManager),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<ApplicationUser>>.Instance,
            new FakeSchemeProvider(),
            new DefaultUserConfirmation<ApplicationUser>())
    {
        public bool PasswordCheckSucceeded { get; set; }

        public override Task<ExternalLoginInfo?> GetExternalLoginInfoAsync(string? expectedXsrf = null)
        {
            if (!authService.ExternalAuthenticateResult.Succeeded || authService.ExternalAuthenticateResult.Principal is null)
                return Task.FromResult<ExternalLoginInfo?>(null);
            return Task.FromResult<ExternalLoginInfo?>(new ExternalLoginInfo(
                authService.ExternalAuthenticateResult.Principal,
                "Google",
                "google-sub-1",
                "Google"));
        }

        public override Task<Microsoft.AspNetCore.Identity.SignInResult> CheckPasswordSignInAsync(
            ApplicationUser user, string password, bool lockoutOnFailure) =>
            Task.FromResult(PasswordCheckSucceeded
                ? Microsoft.AspNetCore.Identity.SignInResult.Success
                : Microsoft.AspNetCore.Identity.SignInResult.Failed);

        public override async Task SignInAsync(ApplicationUser user, bool isPersistent, string? authenticationMethod = null) =>
            await authService.SignInAsync(new DefaultHttpContext(), IdentityConstants.ApplicationScheme, await CreateUserPrincipalAsync(user), null);

        public override async Task<ClaimsPrincipal> CreateUserPrincipalAsync(ApplicationUser user)
        {
            var id = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], IdentityConstants.ApplicationScheme);
            foreach (var r in await UserManager.GetRolesAsync(user))
                id.AddClaim(new Claim(ClaimTypes.Role, r));
            return new ClaimsPrincipal(id);
        }
    }

    private sealed class FakeUrlHelper(ActionContext actionContext) : IUrlHelper
    {
        public ActionContext ActionContext { get; } = actionContext;
        public string? Action(Microsoft.AspNetCore.Mvc.Routing.UrlActionContext context) => "http://localhost:5002/api/auth/google-callback";
        public string? Content(string? contentPath) => contentPath;
        public bool IsLocalUrl(string? url) => true;
        public string? Link(string? routeName, object? values) => "http://localhost:5002/api/auth/google-callback";
        public string? RouteUrl(Microsoft.AspNetCore.Mvc.Routing.UrlRouteContext routeContext) => "http://localhost:5002/api/auth/google-callback";
    }

    private sealed class StubClaimsFactory(UserManager<ApplicationUser> um)
        : UserClaimsPrincipalFactory<ApplicationUser>(um, Microsoft.Extensions.Options.Options.Create(new IdentityOptions())) { }

    private sealed class FakeSchemeProvider : IAuthenticationSchemeProvider
    {
        public void AddScheme(AuthenticationScheme scheme) { }
        public Task<IEnumerable<AuthenticationScheme>> GetAllSchemesAsync() => Task.FromResult<IEnumerable<AuthenticationScheme>>([]);
        public Task<AuthenticationScheme?> GetDefaultAuthenticateSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultChallengeSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultForbidSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultSignInSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultSignOutSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<IEnumerable<AuthenticationScheme>> GetRequestHandlerSchemesAsync() => Task.FromResult<IEnumerable<AuthenticationScheme>>([]);
        public Task<AuthenticationScheme?> GetSchemeAsync(string name) => Task.FromResult<AuthenticationScheme?>(null);
        public void RemoveScheme(string name) { }
    }

    private sealed class FakeRoleManager()
        : RoleManager<ApplicationRole>(
            new NullRoleStore(),
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            NullLogger<RoleManager<ApplicationRole>>.Instance)
    {
        public List<string> CreatedRoles { get; } = [];
        public override Task<bool> RoleExistsAsync(string roleName) => Task.FromResult(CreatedRoles.Contains(roleName));
        public override Task<IdentityResult> CreateAsync(ApplicationRole role)
        {
            if (role.Name is not null) CreatedRoles.Add(role.Name);
            return Task.FromResult(IdentityResult.Success);
        }
    }

    private sealed class NullStore : IUserStore<ApplicationUser>
    {
        public void Dispose() { }
        public Task<IdentityResult> CreateAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> DeleteAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
        public Task<ApplicationUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) => Task.FromResult<ApplicationUser?>(null);
        public Task<ApplicationUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) => Task.FromResult<ApplicationUser?>(null);
        public Task<string?> GetNormalizedUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.NormalizedUserName);
        public Task<string> GetUserIdAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.Id.ToString());
        public Task<string?> GetUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.UserName);
        public Task SetNormalizedUserNameAsync(ApplicationUser user, string? normalizedName, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SetUserNameAsync(ApplicationUser user, string? userName, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
    }

    private sealed class NullRoleStore : IRoleStore<ApplicationRole>
    {
        public void Dispose() { }
        public Task<IdentityResult> CreateAsync(ApplicationRole role, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> DeleteAsync(ApplicationRole role, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
        public Task<ApplicationRole?> FindByIdAsync(string roleId, CancellationToken cancellationToken) => Task.FromResult<ApplicationRole?>(null);
        public Task<ApplicationRole?> FindByNameAsync(string normalizedRoleName, CancellationToken cancellationToken) => Task.FromResult<ApplicationRole?>(null);
        public Task<string?> GetNormalizedRoleNameAsync(ApplicationRole role, CancellationToken cancellationToken) => Task.FromResult(role.NormalizedName);
        public Task<string> GetRoleIdAsync(ApplicationRole role, CancellationToken cancellationToken) => Task.FromResult(role.Id.ToString());
        public Task<string?> GetRoleNameAsync(ApplicationRole role, CancellationToken cancellationToken) => Task.FromResult(role.Name);
        public Task SetNormalizedRoleNameAsync(ApplicationRole role, string? normalizedName, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SetRoleNameAsync(ApplicationRole role, string? roleName, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IdentityResult> UpdateAsync(ApplicationRole role, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
    }
}

// Verifies Google OAuth origin checks, login enumeration defenses, admin MFA lifecycles, and role policies.
