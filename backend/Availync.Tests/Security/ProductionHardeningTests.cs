using System.Reflection;
using System.Security.Claims;
using Availync.Api.AI;
using Availync.Api.Auth;
using Availync.Api.Controllers;
using Availync.Api.Email;
using Availync.Api.Extensions;
using Availync.Api.Marketplace.Controllers;
using Availync.Api.Search;
using Availync.Api.Services;
using Availync.Core.Models;
using Availync.Data;
using Availync.Data.Catalogue;
using Availync.Data.Marketplace;
using Availync.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Availync.Tests.Security;

public sealed class ProductionHardeningTests
{
    [Fact]
    public async Task AuthLogin_hides_admin_role_and_email_confirmation_until_password_is_verified()
    {
        var admin = NewUser(10, "admin-enum@availync.local", isActive: true, emailConfirmed: true, hasPassword: true, roles: ["Admin"]);
        var unconfirmed = NewUser(11, "unconfirmed@availync.local", isActive: true, emailConfirmed: false, hasPassword: true, roles: ["Customer"]);
        var harness = CreateAuthHarness(admin, unconfirmed);

        var wrongAdmin = await harness.AuthController.Login(new AuthController.LoginRequest(admin.Email!, "WrongPass#999"));
        var wrongAdminResult = Assert.IsType<UnauthorizedObjectResult>(wrongAdmin);
        Assert.DoesNotContain("admin_portal_required", wrongAdminResult.Value?.ToString() ?? string.Empty);

        var rightAdmin = await harness.AuthController.Login(new AuthController.LoginRequest(admin.Email!, "CorrectPass#123"));
        var rightAdminResult = Assert.IsType<ObjectResult>(rightAdmin);
        Assert.Equal(StatusCodes.Status403Forbidden, rightAdminResult.StatusCode);
        Assert.Contains("admin_portal_required", rightAdminResult.Value?.ToString() ?? string.Empty);

        var wrongUnconfirmed = await harness.AuthController.Login(new AuthController.LoginRequest(unconfirmed.Email!, "WrongPass#999"));
        Assert.IsType<UnauthorizedObjectResult>(wrongUnconfirmed);

        var rightUnconfirmed = await harness.AuthController.Login(new AuthController.LoginRequest(unconfirmed.Email!, "CorrectPass#123"));
        var rightUnconfirmedResult = Assert.IsType<ObjectResult>(rightUnconfirmed);
        Assert.Equal(StatusCodes.Status403Forbidden, rightUnconfirmedResult.StatusCode);
        Assert.Contains("email_verification_required", rightUnconfirmedResult.Value?.ToString() ?? string.Empty);
    }

    [Fact]
    public async Task VerifyEmailOtp_does_not_sign_admin_into_application_scheme()
    {
        var admin = NewUser(20, "admin-otp@availync.local", isActive: true, emailConfirmed: false, hasPassword: true, roles: ["Admin"]);
        var harness = CreateAuthHarness(admin);
        var issued = harness.OtpService.Issue(admin.Id, admin.Email!, OtpPurpose.EmailVerification);
        Assert.True(issued.Issued);

        var res = await harness.AuthController.VerifyEmailOtp(new AuthController.VerifyEmailOtpRequest(admin.Email!, issued.Code!));
        var ok = Assert.IsType<OkObjectResult>(res);
        Assert.Contains("adminPortalRequired", ok.Value?.ToString() ?? string.Empty);
        Assert.Empty(harness.AuthService.SignedInSchemes);
    }

    [Fact]
    public async Task VerifyPasswordlessLoginOtp_verifies_otp_before_revealing_admin_status()
    {
        var admin = NewUser(21, "admin-pwl@availync.local", isActive: true, emailConfirmed: true, hasPassword: true, roles: ["Admin"]);
        var harness = CreateAuthHarness(admin);
        var issued = harness.OtpService.Issue(admin.Id, admin.Email!, OtpPurpose.PasswordlessLogin);

        var bad = await harness.AuthController.VerifyPasswordlessLoginOtp(new AuthController.VerifyLoginOtpRequest(admin.Email!, "000000"));
        Assert.IsType<UnauthorizedObjectResult>(bad);

        var good = await harness.AuthController.VerifyPasswordlessLoginOtp(new AuthController.VerifyLoginOtpRequest(admin.Email!, issued.Code!));
        var forbidden = Assert.IsType<ObjectResult>(good);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
        Assert.Contains("admin_portal_required", forbidden.Value?.ToString() ?? string.Empty);
        Assert.Empty(harness.AuthService.SignedInSchemes);
    }

    [Fact]
    public async Task GoogleOnlyUser_requires_email_reauth_code_before_email_change()
    {
        var user = NewUser(30, "google-only@availync.local", isActive: true, emailConfirmed: true, hasPassword: false, roles: ["Customer"]);
        var harness = CreateAuthHarness(user);
        harness.SetAuthenticatedUser(user);

        var missing = await harness.AuthController.RequestEmailChange(new AuthController.RequestEmailChangeRequest("next@availync.local"));
        var missingResult = Assert.IsType<UnauthorizedObjectResult>(missing);
        Assert.Contains("reauth_required", missingResult.Value?.ToString() ?? string.Empty);

        var reauth = harness.OtpService.Issue(user.Id, user.Email!, OtpPurpose.EmailChangeReauth);
        var ok = await harness.AuthController.RequestEmailChange(
            new AuthController.RequestEmailChangeRequest("next@availync.local", CurrentEmailCode: reauth.Code));
        Assert.IsType<OkObjectResult>(ok);
    }

    [Fact]
    public async Task SetPassword_preserves_admin_mfa_amr_claim()
    {
        var user = NewUser(35, "mfa-admin@availync.local", isActive: true, emailConfirmed: true, hasPassword: false, roles: ["Admin"]);
        var harness = CreateAuthHarness(user);
        harness.SetAuthenticatedUser(user, withMfaClaim: true);

        var res = await harness.AuthController.SetPassword(new AuthController.SetPasswordRequest("NewAdminPass#123", "NewAdminPass#123"));
        Assert.IsType<OkObjectResult>(res);

        var signedInPrincipal = Assert.Single(harness.AuthService.SignedInPrincipals);
        Assert.True(signedInPrincipal.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue));
    }

    [Fact]
    public async Task Session_and_mfa_setup_status_return_200_anonymously()
    {
        var harness = CreateAuthHarness();
        var sessionRes = Assert.IsType<OkObjectResult>(await harness.AuthController.Session());
        Assert.Contains("authenticated = False", sessionRes.Value?.ToString() ?? string.Empty);

        var services = new ServiceCollection();
        services.AddDataProtection();
        var sp = services.BuildServiceProvider();
        var adminAuth = new AdminAuthController(
            harness.Users,
            harness.SignInManager,
            sp.GetRequiredService<IDataProtectionProvider>(),
            new NoOpAuditService())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = sp } }
        };
        var statusRes = Assert.IsType<OkObjectResult>(await adminAuth.GetMfaSetupStatus());
        Assert.Contains("hasActiveSetup = False", statusRes.Value?.ToString() ?? string.Empty);
    }

    [Fact]
    public void Ai_controllers_enforce_antiforgery_and_public_endpoints_have_rate_limiting()
    {
        Assert.Null(typeof(NlpSearchController).GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>());
        Assert.Null(typeof(AssistantController).GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>());
        Assert.Null(typeof(AiHealthController).GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>());

        Assert.Equal(AuthExtensions.PublicSearchRateLimitPolicy,
            typeof(TeamBuilderController).GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName);
        Assert.Equal(AuthExtensions.PublicSearchRateLimitPolicy,
            typeof(ProblemDescriptionController).GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName);
        Assert.Equal(AuthExtensions.PublicSearchRateLimitPolicy,
            typeof(SearchController).GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName);
        Assert.Equal(AuthExtensions.PublicSearchRateLimitPolicy,
            typeof(LocationsController).GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName);
        Assert.Equal(AuthExtensions.PublicSearchRateLimitPolicy,
            typeof(HealthController).GetMethod(nameof(HealthController.CheckDb))?.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName);
        Assert.Null(typeof(HealthController).GetMethod(nameof(HealthController.Live))?.GetCustomAttribute<EnableRateLimitingAttribute>());
    }

    [Fact]
    public void AssistantController_ignores_spoofed_guest_session_id_when_data_protection_is_configured()
    {
        var services = new ServiceCollection();
        services.AddDataProtection();
        var sp = services.BuildServiceProvider();
        var assistant = new StubAssistantService();
        var controller = new AssistantController(
            assistant,
            new StubCurrentUser(null),
            null,
            sp.GetRequiredService<IDataProtectionProvider>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = sp } }
        };

        var histRes = Assert.IsType<OkObjectResult>(controller.GetHistory("conv-1", "attacker-spoofed-id"));
        Assert.Empty(((AssistantHistoryResponse)histRes.Value!).Messages);
        Assert.Null(assistant.LastOwnerKey);
    }

    [Fact]
    public async Task Provider_controllers_enforce_onboarding_policy_and_block_admin_and_suspended_profiles()
    {
        Assert.Contains(typeof(ProviderListingsController).GetCustomAttributes<AuthorizeAttribute>(),
            a => a.Policy == AuthPolicies.ProviderOnboarding);
        Assert.Contains(typeof(ProviderPortfolioController).GetCustomAttributes<AuthorizeAttribute>(),
            a => a.Policy == AuthPolicies.ProviderOnboarding);

        var admin = NewUser(40, "admin-prov@availync.local", true, true, true, ["Admin"]);
        var suspended = NewUser(41, "susp-prov@availync.local", true, true, true, ["Customer", "Provider"]);
        var harness = CreateAuthHarness(admin, suspended);
        var repo = new StubProviderCatalogueRepo(suspended.Id, "Suspended");
        var refresher = new RecordingRefresher();

        var adminController = new ProviderProfileController(new StubCurrentUser(admin.Id), repo, refresher, harness.Users);
        var adminRes = await adminController.SaveProfile(ValidProfileRequest(), CancellationToken.None);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(adminRes).StatusCode);

        var suspController = new ProviderProfileController(new StubCurrentUser(suspended.Id), repo, refresher, harness.Users);
        var suspRes = await suspController.SaveProfile(ValidProfileRequest(), CancellationToken.None);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(suspRes).StatusCode);
    }

    [Theory]
    [InlineData("http://example.com/a.jpg", false)]
    [InlineData("https://user:pass@example.com/a.jpg", false)]
    [InlineData("https://localhost/a.jpg", false)]
    [InlineData("https://127.0.0.1/a.jpg", false)]
    [InlineData("https://169.254.169.254/latest/meta-data/", false)]
    [InlineData("https://10.0.0.5/a.jpg", false)]
    [InlineData("https://[::1]/a.jpg", false)]
    [InlineData("https://cdn.example.com/work.jpg", true)]
    public async Task ProviderPortfolio_rejects_unsafe_media_urls(string url, bool allowed)
    {
        var controller = new ProviderPortfolioController(
            new StubCurrentUser(50),
            new StubPortfolioRepo(),
            new RecordingRefresher());

        var res = await controller.CreateItem(
            new Availync.Api.Contracts.ProviderPortfolioRequest
            {
                Title = "Work sample",
                Description = "desc",
                MediaUrl = url
            },
            CancellationToken.None);

        if (allowed)
            Assert.IsType<CreatedAtActionResult>(res);
        else
            Assert.IsType<BadRequestObjectResult>(res);
    }

    [Fact]
    public async Task Offers_and_jobs_controllers_refresh_provider_index_and_validate_bounds()
    {
        var repo = new StubMarketplaceRepo { ProviderUserIdForJob = 99 };
        var refresher = new RecordingRefresher();
        var offers = new OffersController(repo, new StubCurrentUser(1), refresher, NullLogger<OffersController>.Instance);
        var jobs = new JobsController(repo, new StubCurrentUser(99), null, null, refresher, NullLogger<JobsController>.Instance);
        var requests = new RequestsController(repo, new StubCurrentUser(1));

        var pastOffer = await offers.CreateOffer(1, new SubmitOfferApiRequest(500, DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddHours(1), "Work"), CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(pastOffer);

        var hugeOffer = await offers.CreateOffer(1, new SubmitOfferApiRequest(99_999_999m, DateTime.UtcNow.AddHours(1), DateTime.UtcNow.AddHours(3), "Work"), CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(hugeOffer);

        var longReq = await requests.Create(new CreateRequestApiRequest(
            1, new string('x', 2001), "Lahore", "Street", 31.5, 74.3, "Area", null, null, null, null), CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(longReq);

        Assert.IsType<OkObjectResult>(await offers.AcceptOffer(5, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await jobs.CompleteJob(5, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await jobs.CancelJob(5, new CancelJobApiRequest("Schedule conflict"), CancellationToken.None));
        Assert.Equal([99, 99, 99], refresher.RefreshedIds);
    }

    [Fact]
    public async Task ProblemDescriptionController_uses_single_batched_skill_query()
    {
        var catalogue = new CountingCatalogueRepo();
        var controller = new ProblemDescriptionController(catalogue);
        var res = await controller.DescribeProblem(new DescribeProblemRequest("AC is leaking water in lounge"), CancellationToken.None);
        Assert.IsType<OkObjectResult>(res);
        Assert.Equal(1, catalogue.BatchedSkillCalls);
        Assert.Equal(0, catalogue.PerCategorySkillCalls);
    }

    [Fact]
    public async Task PasswordResetService_blocks_admin_accounts_and_tracks_failed_otp_attempts()
    {
        var admin = NewUser(60, "admin-reset@availync.local", true, true, true, ["Admin"]);
        var customer = NewUser(61, "cust-reset@availync.local", true, true, true, ["Customer"]);
        var harness = CreateAuthHarness(admin, customer);
        var sender = new RecordingResetEmailSender();
        var service = new PasswordResetService(
            harness.Users,
            sender,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Frontend:BaseUrl"] = "http://localhost:5173" }).Build(),
            NullLogger<PasswordResetService>.Instance,
            harness.OtpService);

        await service.SendResetLinkIfEligibleAsync(admin.Email!);
        Assert.Equal(0, sender.SentCount);

        var adminOtp = harness.OtpService.Issue(admin.Id, admin.Email!, OtpPurpose.PasswordReset);
        Assert.Equal(PasswordResetOutcome.InvalidRequest, await service.ResetWithOtpAsync(
            new ResetPasswordWithOtpRequest(admin.Email!, adminOtp.Code!, "NewAdmin#1234", "NewAdmin#1234")));

        harness.OtpService.Issue(customer.Id, customer.Email!, OtpPurpose.PasswordReset);
        var badRes = await service.ResetWithOtpAsync(
            new ResetPasswordWithOtpRequest(customer.Email!, "000000", "NewCust#1234", "NewCust#1234"));
        Assert.Equal(PasswordResetOutcome.InvalidRequest, badRes);
        Assert.Equal(1, customer.AccessFailedCount);
    }

    [Fact]
    public async Task AdminUsersController_blocks_inactive_admin_promotion_and_last_admin_demotion()
    {
        var admin = NewUser(70, "sole-admin@availync.local", true, true, true, ["Admin"]);
        var inactive = NewUser(71, "inactive@availync.local", false, true, true, ["Customer"]);
        var harness = CreateAuthHarness(admin, inactive);
        var accounts = new AccountService(harness.Users, harness.SignInManager, new RecordingRefresher());
        var controller = new AdminUsersController(accounts, harness.Users, new StubCurrentUser(admin.Id), new NoOpAuditService())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var promo = await controller.UpdateRole(inactive.Id, new UpdateUserRoleRequest("Admin", true), CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(promo);

        var deactivate = await controller.Deactivate(admin.Id);
        Assert.IsType<BadRequestObjectResult>(deactivate);

        var otherAdminActor = new AdminUsersController(accounts, harness.Users, new StubCurrentUser(999), new NoOpAuditService())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var revokeLast = await otherAdminActor.UpdateRole(admin.Id, new UpdateUserRoleRequest("Admin", false), CancellationToken.None);
        Assert.IsType<ConflictObjectResult>(revokeLast);
    }

    private static ApplicationUser NewUser(int id, string email, bool isActive, bool emailConfirmed, bool hasPassword, string[] roles) => new()
    {
        Id = id,
        UserName = email,
        Email = email,
        DisplayName = $"User {id}",
        IsActive = isActive,
        EmailConfirmed = emailConfirmed,
        PasswordHash = hasPassword ? "CorrectPass#123" : null,
        SecurityStamp = Guid.NewGuid().ToString("N"),
        RolesForTest = roles.ToList()
    };

    private static Availync.Api.Contracts.ProviderProfileRequest ValidProfileRequest() =>
        new()
        {
            Bio = "Experienced technician",
            ClaimedExperienceYears = 5,
            AreaId = 1,
            AddressText = "Lahore",
            ServiceRadiusKm = 15
        };

    private static AuthHarness CreateAuthHarness(params ApplicationUser[] seedUsers)
    {
        var store = new InMemoryUserStore(seedUsers);
        var users = new TestUserManager(store);
        var authService = new FakeAuthenticationService();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IAuthenticationService>(authService);
        var sp = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = sp };
        var contextAccessor = new HttpContextAccessor { HttpContext = httpContext };
        var signInManager = new TestSignInManager(users, contextAccessor);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Frontend:BaseUrl"] = "http://localhost:5173",
                ["Email:SendLoginAlerts"] = "false"
            })
            .Build();
        var otp = new OtpService(config);
        var controller = new AuthController(
            users,
            signInManager,
            new StubProfileExistsRepo(),
            config,
            new SimpleHostEnvironment(),
            new NoOpAuditService(),
            otp)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };
        return new AuthHarness(users, signInManager, authService, otp, controller, httpContext);
    }

    private sealed record AuthHarness(
        TestUserManager Users,
        TestSignInManager SignInManager,
        FakeAuthenticationService AuthService,
        OtpService OtpService,
        AuthController AuthController,
        DefaultHttpContext HttpContext)
    {
        public void SetAuthenticatedUser(ApplicationUser user, bool withMfaClaim = false)
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.Id.ToString()) };
            if (withMfaClaim)
                claims.Add(new Claim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue));
            HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(claims, IdentityConstants.ApplicationScheme));
        }
    }

    private sealed class ApplicationUser : Availync.Identity.ApplicationUser
    {
        public List<string> RolesForTest { get; set; } = [];
    }

    private sealed class InMemoryUserStore(IEnumerable<Availync.Identity.ApplicationUser> seed) : IUserStore<Availync.Identity.ApplicationUser>
    {
        public List<Availync.Identity.ApplicationUser> Users { get; } = seed.ToList();
        public void Dispose() { }
        public Task<string> GetUserIdAsync(Availync.Identity.ApplicationUser user, CancellationToken ct) => Task.FromResult(user.Id.ToString());
        public Task<string?> GetUserNameAsync(Availync.Identity.ApplicationUser user, CancellationToken ct) => Task.FromResult(user.UserName);
        public Task SetUserNameAsync(Availync.Identity.ApplicationUser user, string? userName, CancellationToken ct) { user.UserName = userName; return Task.CompletedTask; }
        public Task<string?> GetNormalizedUserNameAsync(Availync.Identity.ApplicationUser user, CancellationToken ct) => Task.FromResult(user.UserName?.ToUpperInvariant());
        public Task SetNormalizedUserNameAsync(Availync.Identity.ApplicationUser user, string? normalizedName, CancellationToken ct) => Task.CompletedTask;
        public Task<IdentityResult> CreateAsync(Availync.Identity.ApplicationUser user, CancellationToken ct) { Users.Add(user); return Task.FromResult(IdentityResult.Success); }
        public Task<IdentityResult> UpdateAsync(Availync.Identity.ApplicationUser user, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> DeleteAsync(Availync.Identity.ApplicationUser user, CancellationToken ct) { Users.Remove(user); return Task.FromResult(IdentityResult.Success); }
        public Task<Availync.Identity.ApplicationUser?> FindByIdAsync(string userId, CancellationToken ct) => Task.FromResult(Users.FirstOrDefault(u => u.Id.ToString() == userId));
        public Task<Availync.Identity.ApplicationUser?> FindByNameAsync(string normalizedUserName, CancellationToken ct) => Task.FromResult(Users.FirstOrDefault(u => string.Equals(u.UserName, normalizedUserName, StringComparison.OrdinalIgnoreCase)));
    }

    private sealed class TestUserManager(InMemoryUserStore store)
        : UserManager<Availync.Identity.ApplicationUser>(
            store,
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            new PasswordHasher<Availync.Identity.ApplicationUser>(),
            [], [], new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<UserManager<Availync.Identity.ApplicationUser>>.Instance)
    {
        public override Task<Availync.Identity.ApplicationUser?> FindByEmailAsync(string email) =>
            Task.FromResult(store.Users.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)));
        public override Task<Availync.Identity.ApplicationUser?> FindByIdAsync(string userId) =>
            Task.FromResult(store.Users.FirstOrDefault(u => u.Id.ToString() == userId));
        public override Task<bool> CheckPasswordAsync(Availync.Identity.ApplicationUser user, string password) =>
            Task.FromResult(user.PasswordHash == password);
        public override Task<bool> HasPasswordAsync(Availync.Identity.ApplicationUser user) =>
            Task.FromResult(!string.IsNullOrEmpty(user.PasswordHash));
        public override Task<IdentityResult> AddPasswordAsync(Availync.Identity.ApplicationUser user, string password)
        {
            user.PasswordHash = password;
            return Task.FromResult(IdentityResult.Success);
        }
        public override Task<IdentityResult> UpdateSecurityStampAsync(Availync.Identity.ApplicationUser user)
        {
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            return Task.FromResult(IdentityResult.Success);
        }
        public override Task<bool> IsLockedOutAsync(Availync.Identity.ApplicationUser user) => Task.FromResult(false);
        public override Task<IdentityResult> AccessFailedAsync(Availync.Identity.ApplicationUser user)
        {
            user.AccessFailedCount++;
            return Task.FromResult(IdentityResult.Success);
        }
        public override Task<IdentityResult> ResetAccessFailedCountAsync(Availync.Identity.ApplicationUser user)
        {
            user.AccessFailedCount = 0;
            return Task.FromResult(IdentityResult.Success);
        }
        public override Task<bool> IsInRoleAsync(Availync.Identity.ApplicationUser user, string role) =>
            Task.FromResult(user is ApplicationUser tu && tu.RolesForTest.Any(r => r.Equals(role, StringComparison.OrdinalIgnoreCase)));
        public override Task<IList<string>> GetRolesAsync(Availync.Identity.ApplicationUser user) =>
            Task.FromResult<IList<string>>(user is ApplicationUser tu ? tu.RolesForTest.ToList() : []);
        public override Task<IList<Availync.Identity.ApplicationUser>> GetUsersInRoleAsync(string roleName) =>
            Task.FromResult<IList<Availync.Identity.ApplicationUser>>(
                store.Users.Where(u => u is ApplicationUser tu && tu.RolesForTest.Any(r => r.Equals(roleName, StringComparison.OrdinalIgnoreCase))).ToList());
        public override Task<IdentityResult> AddToRoleAsync(Availync.Identity.ApplicationUser user, string role)
        {
            if (user is ApplicationUser tu && !tu.RolesForTest.Contains(role)) tu.RolesForTest.Add(role);
            return Task.FromResult(IdentityResult.Success);
        }
        public override Task<IdentityResult> RemoveFromRoleAsync(Availync.Identity.ApplicationUser user, string role)
        {
            if (user is ApplicationUser tu) tu.RolesForTest.RemoveAll(r => r.Equals(role, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(IdentityResult.Success);
        }
    }

    private sealed class TestSignInManager(UserManager<Availync.Identity.ApplicationUser> users, IHttpContextAccessor accessor)
        : SignInManager<Availync.Identity.ApplicationUser>(
            users, accessor, new StubClaimsFactory(),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<Availync.Identity.ApplicationUser>>.Instance,
            new AuthenticationSchemeProvider(Microsoft.Extensions.Options.Options.Create(new AuthenticationOptions())),
            new DefaultUserConfirmation<Availync.Identity.ApplicationUser>())
    {
        public override Task<ClaimsPrincipal> CreateUserPrincipalAsync(Availync.Identity.ApplicationUser user)
        {
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], IdentityConstants.ApplicationScheme);
            return Task.FromResult(new ClaimsPrincipal(identity));
        }
    }

    private sealed class StubClaimsFactory : IUserClaimsPrincipalFactory<Availync.Identity.ApplicationUser>
    {
        public Task<ClaimsPrincipal> CreateAsync(Availync.Identity.ApplicationUser user) =>
            Task.FromResult(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], IdentityConstants.ApplicationScheme)));
    }

    private sealed class FakeAuthenticationService : IAuthenticationService
    {
        public List<string?> SignedInSchemes { get; } = [];
        public List<ClaimsPrincipal> SignedInPrincipals { get; } = [];
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            SignedInSchemes.Add(scheme);
            SignedInPrincipals.Add(principal);
            return Task.CompletedTask;
        }
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private sealed class SimpleHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Availync.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubProfileExistsRepo : IProviderProfileRepository
    {
        public Task<bool> HasProviderProfileAsync(int userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasNonSuspendedProviderProfileAsync(int userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> IsActiveProviderAsync(int userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<string?> GetProviderProfileStatusAsync(int userId, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class NoOpAuditService : IAdminAuditService
    {
        public Task LogAsync(int adminUserId, string actionType, string entityType, int? entityId, string summary, CancellationToken ct = default) => Task.CompletedTask;
        public Task RecordTermsAcceptanceAsync(int userId, string termsVersion, string source, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string?> GetLatestTermsVersionAsync(int userId, CancellationToken ct = default) => Task.FromResult<string?>(AuthConstants.CurrentTermsVersion);
    }

    private sealed class StubCurrentUser(int? userId) : ICurrentUser
    {
        public int? UserId => userId;
        public string? Email => userId.HasValue ? $"u{userId}@availync.local" : null;
        public bool IsAuthenticated => userId.HasValue;
        public IEnumerable<string> Roles => [];
        public int RequireUserId() => userId ?? throw new UnauthorizedAccessException();
    }

    private sealed class RecordingRefresher : IProviderIndexRefresher
    {
        public List<int> RefreshedIds { get; } = [];
        public Task RefreshProviderAsync(int providerId) { RefreshedIds.Add(providerId); return Task.CompletedTask; }
    }

    private sealed class StubProviderCatalogueRepo(int userId, string status) : IProviderCatalogueRepository
    {
        public Task<ProviderProfileDetails?> GetProfileAsync(int providerUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(providerUserId == userId
                ? new ProviderProfileDetails
                {
                    ProviderUserId = userId,
                    ProfileStatus = status,
                    Bio = "Bio",
                    ClaimedExperienceYears = 3,
                    AreaId = 1,
                    AreaName = "Lahore",
                    Latitude = 31.5m,
                    Longitude = 74.3m,
                    ServiceRadiusKm = 10,
                    CreatedAtUtc = DateTime.UtcNow,
                    UpdatedAtUtc = DateTime.UtcNow
                }
                : null);
        public Task<string> SaveProfileAsync(int providerUserId, ProviderProfileWriteModel model, CancellationToken cancellationToken = default) =>
            Task.FromResult("Draft");
    }

    private sealed class StubPortfolioRepo : IProviderPortfolioRepository
    {
        public Task<IReadOnlyList<ProviderPortfolioItem>> GetItemsAsync(int providerUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProviderPortfolioItem>>([]);
        public Task<int> CreateItemAsync(int providerUserId, ProviderPortfolioWriteModel model, CancellationToken cancellationToken = default) =>
            Task.FromResult(1);
        public Task<bool> UpdateItemAsync(int providerUserId, int itemId, ProviderPortfolioWriteModel model, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
        public Task<bool> DeleteItemAsync(int providerUserId, int itemId, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    private sealed class StubMarketplaceRepo : IMarketplaceRepository
    {
        public int? ProviderUserIdForJob { get; init; }
        public Task<int> CreateRequestAsync(CreateRequestCommand command, CancellationToken ct = default) => Task.FromResult(1);
        public Task<PagedResult<RequestSummaryDto>> GetCustomerRequestsAsync(int customerUserId, int page = 1, int pageSize = 20, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<PagedResult<RequestSummaryDto>> GetProviderInboxAsync(int providerUserId, int page = 1, int pageSize = 20, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<PagedResult<JobListItemDto>> GetMyJobsAsync(int userId, JobStatus? status = null, int page = 1, int pageSize = 20, string? role = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<ProviderDashboardStatsDto> GetProviderDashboardAsync(int providerUserId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<CustomerDashboardStatsDto> GetCustomerDashboardAsync(int customerUserId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AdminDashboardStatsDto> GetAdminDashboardAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<RequestDetailDto?> GetRequestDetailsAsync(int requestId, int requestingUserId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task CancelRequestAsync(int requestId, int actingUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<int> CreateOfferAsync(CreateOfferCommand command, CancellationToken ct = default) => Task.FromResult(1);
        public Task<int> CounterOfferAsync(CounterOfferCommand command, CancellationToken ct = default) => Task.FromResult(1);
        public Task RejectOfferAsync(int offerId, int actingUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task WithdrawOfferAsync(int offerId, int actingUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<int> AcceptOfferAsync(int offerId, int actingUserId, CancellationToken ct = default) => Task.FromResult(5);
        public Task StartJobAsync(int jobId, int providerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task CompleteJobAsync(int jobId, int providerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task CancelJobAsync(int jobId, int actingUserId, string reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task<int?> GetJobProviderUserIdAsync(int jobId, CancellationToken ct = default) => Task.FromResult(ProviderUserIdForJob);
        public Task<int> CreateInspectionAsync(CreateInspectionCommand command, CancellationToken ct = default) => Task.FromResult(1);
        public Task<PagedResult<InspectionListItemDto>> GetMyInspectionsAsync(int userId, InspectionStatus? status = null, int page = 1, int pageSize = 20, string? role = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<InspectionDto?> GetInspectionDetailsAsync(int inspectionId, int requestingUserId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task AcceptInspectionAsync(int inspectionId, int customerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task RejectInspectionAsync(int inspectionId, int customerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task CancelInspectionAsync(int inspectionId, int actingUserId, string reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task StartInspectionAsync(int inspectionId, int providerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task CompleteInspectionAsync(int inspectionId, int providerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<int> CreateFinalOfferFromInspectionAsync(CreateFinalOfferFromInspectionCommand command, CancellationToken ct = default) => Task.FromResult(1);
        public Task<int?> GetInspectionProviderUserIdAsync(int inspectionId, CancellationToken ct = default) => Task.FromResult(ProviderUserIdForJob);
    }

    private sealed class CountingCatalogueRepo : ICatalogueNameRepository
    {
        public int BatchedSkillCalls { get; private set; }
        public int PerCategorySkillCalls { get; private set; }
        public Task<IReadOnlyList<CatalogueName>> GetActiveCategoriesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CatalogueName>>([new(1, "AC & Appliances"), new(2, "Plumber")]);
        public Task<IReadOnlyList<CatalogueName>> GetActiveSkillsForCategoryAsync(int categoryId, CancellationToken cancellationToken = default)
        {
            PerCategorySkillCalls++;
            return Task.FromResult<IReadOnlyList<CatalogueName>>([]);
        }
        public Task<IReadOnlyDictionary<int, IReadOnlyList<CatalogueName>>> GetActiveSkillsByCategoryAsync(CancellationToken cancellationToken = default)
        {
            BatchedSkillCalls++;
            return Task.FromResult<IReadOnlyDictionary<int, IReadOnlyList<CatalogueName>>>(new Dictionary<int, IReadOnlyList<CatalogueName>>
            {
                [1] = [new(1, "AC Leak Repair")],
                [2] = [new(2, "Pipe Leak")]
            });
        }
        public Task<IReadOnlyList<CatalogueName>> GetActiveAreasAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CatalogueName>>([]);
    }

    private sealed class RecordingResetEmailSender : IPasswordResetEmailSender
    {
        public int SentCount { get; private set; }
        public Task SendPasswordResetEmailAsync(string recipientEmail, string displayName, string resetUrl, CancellationToken cancellationToken = default)
        {
            SentCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class StubAssistantService : IAvailyncAssistantService
    {
        public string? LastOwnerKey { get; private set; }
        public Task<AssistantChatResponse> ChatAsync(AssistantChatRequest request, string ownerKey, CancellationToken ct = default)
        {
            LastOwnerKey = ownerKey;
            return Task.FromResult(new AssistantChatResponse("c1", "ok", "test", "stub", false, null, [], null, DateTimeOffset.UtcNow));
        }
        public IReadOnlyList<AssistantTurnDto> GetHistory(string conversationId, string ownerKey)
        {
            LastOwnerKey = ownerKey;
            return [];
        }
        public bool ClearConversation(string conversationId, string ownerKey)
        {
            LastOwnerKey = ownerKey;
            return false;
        }
    }
}

// Verifies authentication, CSRF, authorization, rate limiting, validation, and batched catalogue hardening.
