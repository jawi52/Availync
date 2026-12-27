using System.Collections.Concurrent;
using System.Security.Claims;
using Availync.Api.Auth;
using Availync.Api.Email;
using Availync.Api.Services;
using Availync.Data;
using Availync.Data.Notifications;
using Availync.Identity;
using Microsoft.AspNetCore.Authentication;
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

public sealed class OtpAndTransactionalEmailTests
{
    [Fact]
    public void OtpService_enforces_expiry_attempts_cooldown_binding_and_concurrency_single_use()
    {
        var now = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Otp:ExpiryMinutes"] = "5",
                ["Otp:MaxVerificationAttempts"] = "5",
                ["Otp:ResendCooldownSeconds"] = "60",
                ["Otp:Pepper"] = "unit-test-hmac-pepper-secret"
            })
            .Build();

        var service = new OtpService(config, () => now);
        var issued = service.Issue(42, "user@availync.pk", OtpPurpose.EmailVerification);
        Assert.True(issued.Issued);
        Assert.NotNull(issued.Code);
        Assert.Equal(6, issued.Code!.Length);
        Assert.True(issued.Code.All(char.IsDigit));

        // Cooldown prevents immediate resend
        var cooldown = service.Issue(42, "user@availync.pk", OtpPurpose.EmailVerification);
        Assert.False(cooldown.Issued);
        Assert.True(cooldown.CooldownRemainingSeconds > 0);

        // Purpose / User mismatch rejected
        var wrongPurpose = service.VerifyAndConsume(42, "user@availync.pk", OtpPurpose.PasswordlessLogin, issued.Code);
        Assert.False(wrongPurpose.Succeeded);
        var wrongUser = service.VerifyAndConsume(99, "user@availync.pk", OtpPurpose.EmailVerification, issued.Code);
        Assert.False(wrongUser.Succeeded);

        // Concurrent single-use consumption succeeds exactly once
        var outcomes = new ConcurrentBag<bool>();
        Parallel.For(0, 12, _ =>
        {
            var res = service.VerifyAndConsume(42, "user@availync.pk", OtpPurpose.EmailVerification, issued.Code);
            outcomes.Add(res.Succeeded);
        });
        Assert.Equal(1, outcomes.Count(x => x));

        // Expired code fails even after cooldown
        now = now.AddMinutes(2);
        var second = service.Issue(42, "user@availync.pk", OtpPurpose.PasswordlessLogin);
        Assert.True(second.Issued);
        now = now.AddMinutes(6);
        var expired = service.VerifyAndConsume(42, "user@availync.pk", OtpPurpose.PasswordlessLogin, second.Code);
        Assert.False(expired.Succeeded);
        Assert.Equal("otp_expired", expired.ErrorCode);

        // Max 5 incorrect attempts invalidates OTP even if valid code entered on attempt 6
        var third = service.Issue(42, "user@availync.pk", OtpPurpose.EmailChange);
        Assert.True(third.Issued);
        for (int i = 0; i < 4; i++)
        {
            var bad = service.VerifyAndConsume(42, "user@availync.pk", OtpPurpose.EmailChange, "000001");
            Assert.False(bad.Succeeded);
        }
        var fifth = service.VerifyAndConsume(42, "user@availync.pk", OtpPurpose.EmailChange, "000002");
        Assert.False(fifth.Succeeded);
        Assert.Equal("otp_attempts_exceeded", fifth.ErrorCode);

        var afterMax = service.VerifyAndConsume(42, "user@availync.pk", OtpPurpose.EmailChange, third.Code);
        Assert.False(afterMax.Succeeded);
    }

    [Fact]
    public void EmailTemplates_escape_html_and_render_responsive_html_plus_plaintext()
    {
        var welcome = AvailyncEmailTemplates.BuildWelcomeEmail("Ali <script>alert(1)</script>", "https://availync.app");
        Assert.Equal("Welcome to Availync", welcome.Subject);
        Assert.DoesNotContain("<script>", welcome.HtmlBody);
        Assert.Contains("&lt;script&gt;", welcome.HtmlBody);
        Assert.Contains("https://availync.app/favicon.png", welcome.HtmlBody);
        Assert.Contains("alt=\"Availync\"", welcome.HtmlBody);
        Assert.Contains("#1F4B3F", welcome.HtmlBody);
        Assert.Contains("support@availync.app", welcome.HtmlBody);
        Assert.Contains("Welcome to Availync", welcome.TextBody);

        var otp = AvailyncEmailTemplates.BuildEmailVerificationOtpEmail("Ayesha", "654321", 5);
        Assert.Contains("654321", otp.HtmlBody);
        Assert.Contains("654321", otp.TextBody);
        Assert.Contains("5 minutes", otp.HtmlBody);

        var emailChanged = AvailyncEmailTemplates.BuildEmailChangedSecurityAlertEmail(
            "Hamza", "old@availync.pk", "new@availync.pk", DateTimeOffset.UtcNow);
        Assert.Contains("old@availync.pk", emailChanged.HtmlBody);
        Assert.Contains("new@availync.pk", emailChanged.HtmlBody);
        Assert.Contains("SECURITY ALERT", emailChanged.TextBody);
    }

    [Fact]
    public void SqlOtpStore_OtpRow_uses_DateTime_for_SQL_DATETIME2_columns()
    {
        var otpRowType = typeof(SqlOtpStore).GetNestedType("OtpRow", System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(otpRowType);
        Assert.Equal(typeof(DateTime), otpRowType!.GetProperty("IssuedAtUtc")!.PropertyType);
        Assert.Equal(typeof(DateTime), otpRowType.GetProperty("ExpiresAtUtc")!.PropertyType);
    }

    [Fact]
    public async Task Register_returns_email_verification_required_for_existing_unverified_active_account()
    {
        var emailService = new CapturingEmailService();
        var userManager = new InMemoryUserManager();
        userManager.Seed(new ApplicationUser
        {
            Id = 88,
            Email = "unverified@availync.pk",
            UserName = "unverified@availync.pk",
            DisplayName = "Unverified",
            IsActive = true,
            EmailConfirmed = false,
            SecurityStamp = "s-88"
        }, "Customer");

        var controller = BuildController(userManager, new StubAuthService(), new OtpService(new ConfigurationBuilder().Build()), emailService, requireEmailOtpOnRegister: true);
        var res = await controller.Register(new AuthController.RegisterRequest(
            "Unverified", "unverified@availync.pk", "StrongPass#1234", "StrongPass#1234", AcceptTerms: true));

        var conflict = Assert.IsType<ConflictObjectResult>(res);
        Assert.Equal("email_verification_required", conflict.Value!.GetType().GetProperty("error")!.GetValue(conflict.Value));
    }

    [Fact]
    public void NotificationOutboxWorker_skips_chat_messages_and_emails_key_lifecycle_events()
    {
        Assert.False(NotificationOutboxWorker.ShouldSendEmailForEvent(NotificationEventTypes.NewMessage));
        Assert.True(NotificationOutboxWorker.ShouldSendEmailForEvent(NotificationEventTypes.RequestCreated));
        Assert.True(NotificationOutboxWorker.ShouldSendEmailForEvent(NotificationEventTypes.OfferReceived));
        Assert.True(NotificationOutboxWorker.ShouldSendEmailForEvent(NotificationEventTypes.OfferAccepted));
        Assert.True(NotificationOutboxWorker.ShouldSendEmailForEvent(NotificationEventTypes.JobCompleted));
        Assert.True(NotificationOutboxWorker.ShouldSendEmailForEvent(NotificationEventTypes.JobCancelled));
        Assert.True(NotificationOutboxWorker.ShouldSendEmailForEvent(NotificationEventTypes.AccountSuspended));
        Assert.True(NotificationOutboxWorker.ShouldSendEmailForEvent("AdminAnnouncement"));
    }

    [Fact]
    public async Task Register_with_otp_verifies_email_blocks_unconfirmed_login_and_sends_welcome()
    {
        var emailService = new CapturingEmailService();
        var userManager = new InMemoryUserManager();
        var authService = new StubAuthService();
        var otp = new OtpService(new ConfigurationBuilder().Build());
        var controller = BuildController(userManager, authService, otp, emailService, requireEmailOtpOnRegister: true);

        var regResult = await controller.Register(new AuthController.RegisterRequest(
            "Bilal Khan", "bilal@availync.pk", "StrongPass#1234", "StrongPass#1234", AcceptTerms: true));

        var created = Assert.IsType<ObjectResult>(regResult);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        Assert.Null(authService.SignedInPrincipal); // Not signed in before OTP verified
        Assert.Single(emailService.Sent);
        var otpCode = ExtractSixDigitOtp(emailService.Sent[0].Content.TextBody);

        // Login attempt before verifying fails with 403 email_verification_required
        var unverifiedLogin = await controller.Login(new AuthController.LoginRequest("bilal@availync.pk", "StrongPass#1234"));
        var blocked = Assert.IsType<ObjectResult>(unverifiedLogin);
        Assert.Equal(StatusCodes.Status403Forbidden, blocked.StatusCode);

        // Wrong OTP fails
        var wrongVerify = await controller.VerifyEmailOtp(new AuthController.VerifyEmailOtpRequest("bilal@availync.pk", "000000"));
        Assert.IsType<BadRequestObjectResult>(wrongVerify);

        // Correct OTP confirms email, signs user in, and dispatches Welcome email
        var okVerify = await controller.VerifyEmailOtp(new AuthController.VerifyEmailOtpRequest("bilal@availync.pk", otpCode));
        Assert.IsType<OkObjectResult>(okVerify);
        Assert.NotNull(authService.SignedInPrincipal);
        Assert.True(userManager.FindByEmail("bilal@availync.pk")!.EmailConfirmed);
        Assert.Equal(2, emailService.Sent.Count);
        Assert.Equal("Welcome to Availync", emailService.Sent[1].Content.Subject);

        // Retrying verification after already verified does NOT send duplicate Welcome email
        var retryVerify = await controller.VerifyEmailOtp(new AuthController.VerifyEmailOtpRequest("bilal@availync.pk", otpCode));
        Assert.IsType<OkObjectResult>(retryVerify);
        Assert.Equal(2, emailService.Sent.Count);

        // Verified user can log in with email + password directly without OTP
        var verifiedLogin = await controller.Login(new AuthController.LoginRequest("bilal@availync.pk", "StrongPass#1234"));
        Assert.IsType<OkObjectResult>(verifiedLogin);

        // Invalid credentials are rejected with 401
        var badLogin = await controller.Login(new AuthController.LoginRequest("bilal@availync.pk", "WrongPass#9999"));
        Assert.IsType<UnauthorizedObjectResult>(badLogin);
    }

    [Fact]
    public void SqlOtpStore_does_not_use_undeclared_Id_parameter_in_otp_queries()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var ioOtpStorePath = Path.Combine(repoRoot, "Availync.Api", "Auth", "IOtpStore.cs");
        var source = File.ReadAllText(ioOtpStorePath);
        Assert.DoesNotContain("WHERE otp_id=@Id", source, StringComparison.Ordinal);
        Assert.Contains("WHERE otp_id=@OtpId", source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Passwordless_login_otp_enforces_admin_separation_and_resists_smtp_failure()
    {
        var emailService = new CapturingEmailService();
        var userManager = new InMemoryUserManager();
        var customer = userManager.Seed(new ApplicationUser
        {
            Id = 55,
            Email = "sara@availync.pk",
            UserName = "sara@availync.pk",
            DisplayName = "Sara",
            IsActive = true,
            EmailConfirmed = true,
            SecurityStamp = "s-55"
        }, "Customer");
        userManager.Seed(new ApplicationUser
        {
            Id = 1,
            Email = "admin@availync.pk",
            UserName = "admin@availync.pk",
            DisplayName = "Admin",
            IsActive = true,
            EmailConfirmed = true,
            SecurityStamp = "s-1"
        }, "Admin");

        var authService = new StubAuthService();
        var otp = new OtpService(new ConfigurationBuilder().Build());
        var controller = BuildController(userManager, authService, otp, emailService, requireEmailOtpOnRegister: true);

        // Unknown email and Admin still yield anti-enumeration 202 without sending mail
        Assert.IsType<AcceptedResult>(await controller.RequestPasswordlessLoginOtp(new AuthController.EmailOtpRequest("unknown@availync.pk")));
        Assert.IsType<AcceptedResult>(await controller.RequestPasswordlessLoginOtp(new AuthController.EmailOtpRequest("admin@availync.pk")));
        Assert.Empty(emailService.Sent);

        // Customer gets OTP and signs in, even if subsequent login alert hits transient SMTP error
        Assert.IsType<AcceptedResult>(await controller.RequestPasswordlessLoginOtp(new AuthController.EmailOtpRequest("sara@availync.pk")));
        var otpMail = Assert.Single(emailService.Sent);
        var code = ExtractSixDigitOtp(otpMail.Content.TextBody);

        emailService.ThrowOnNextSend = true;
        var verifyOk = await controller.VerifyPasswordlessLoginOtp(
            new AuthController.VerifyLoginOtpRequest("sara@availync.pk", code, RememberMe: false));
        Assert.IsType<OkObjectResult>(verifyOk);
        Assert.NotNull(authService.SignedInPrincipal);

        // Reusing same code fails
        var replay = await controller.VerifyPasswordlessLoginOtp(
            new AuthController.VerifyLoginOtpRequest("sara@availync.pk", code));
        Assert.IsType<UnauthorizedObjectResult>(replay);
        Assert.NotNull(customer);
    }

    [Fact]
    public async Task Email_change_otp_updates_email_and_notifies_old_address()
    {
        var emailService = new CapturingEmailService();
        var userManager = new InMemoryUserManager();
        var user = userManager.Seed(new StubUser
        {
            Id = 77,
            Email = "old@availync.pk",
            UserName = "old@availync.pk",
            DisplayName = "Zain",
            IsActive = true,
            EmailConfirmed = true,
            HasPasswordFlag = true,
            SecurityStamp = "s-77"
        }, "Customer");

        var authService = new StubAuthService();
        var otp = new OtpService(new ConfigurationBuilder().Build());
        var controller = BuildController(userManager, authService, otp, emailService, requireEmailOtpOnRegister: false, authenticatedUserId: user.Id);

        // Wrong password blocked
        var badPass = await controller.RequestEmailChange(new AuthController.RequestEmailChangeRequest("new@availync.pk", "WrongPass#123"));
        Assert.IsType<UnauthorizedObjectResult>(badPass);

        // Valid request sends OTP to new email
        var reqOk = await controller.RequestEmailChange(new AuthController.RequestEmailChangeRequest("new@availync.pk", "ValidPass#123"));
        Assert.IsType<OkObjectResult>(reqOk);
        var sentToNew = Assert.Single(emailService.Sent);
        Assert.Equal("new@availync.pk", sentToNew.Recipient);
        var code = ExtractSixDigitOtp(sentToNew.Content.TextBody);

        // Confirm updates email and sends security alert to OLD email
        var confirmOk = await controller.ConfirmEmailChange(new AuthController.ConfirmEmailChangeRequest("new@availync.pk", code));
        Assert.IsType<OkObjectResult>(confirmOk);
        Assert.Equal("new@availync.pk", user.Email);
        Assert.Equal(2, emailService.Sent.Count);
        Assert.Equal("old@availync.pk", emailService.Sent[1].Recipient);
        Assert.Contains("email address changed", emailService.Sent[1].Content.Subject, StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractSixDigitOtp(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text, @"\b(\d{6})\b");
        Assert.True(match.Success, $"Expected 6-digit OTP inside email body:\n{text}");
        return match.Groups[1].Value;
    }

    private static AuthController BuildController(
        InMemoryUserManager userManager,
        StubAuthService authService,
        OtpService otp,
        CapturingEmailService emailService,
        bool requireEmailOtpOnRegister,
        int? authenticatedUserId = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAuthenticationService>(authService);
        var sp = services.BuildServiceProvider();

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:RequireVerifiedEmailOtpOnRegister"] = requireEmailOtpOnRegister ? "true" : "false",
                ["Frontend:BaseUrl"] = "https://availync.app"
            })
            .Build();

        var httpContext = new DefaultHttpContext { RequestServices = sp };
        if (authenticatedUserId.HasValue)
        {
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, authenticatedUserId.Value.ToString())],
                IdentityConstants.ApplicationScheme));
        }

        var signInManager = new StubSignInManager(userManager, authService);
        return new AuthController(
            userManager,
            signInManager,
            new StubProfileRepo(),
            config,
            new StubHostEnv(),
            auditService: null,
            otpService: otp,
            emailService: emailService,
            logger: NullLogger<AuthController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };
    }

    private sealed class CapturingEmailService : IAvailyncEmailService
    {
        public bool IsDeliveryEnabled => true;
        public bool ThrowOnNextSend { get; set; }
        public List<(string Recipient, EmailContent Content)> Sent { get; } = [];

        public Task SendConfirmationEmailAsync(string email, string displayName, string confirmationLink, CancellationToken cancellationToken = default) =>
            SendTemplatedAsync(email, AvailyncEmailTemplates.BuildEmailVerificationOtpEmail(displayName, string.Empty, 60, confirmationLink), cancellationToken);

        public Task SendPasswordResetEmailAsync(string email, string displayName, string resetLink, CancellationToken cancellationToken = default) =>
            SendTemplatedAsync(email, AvailyncEmailTemplates.BuildPasswordResetEmail(displayName, string.Empty, 60, resetLink), cancellationToken);

        public Task SendTemplatedAsync(string recipientEmail, EmailContent content, CancellationToken cancellationToken = default)
        {
            if (ThrowOnNextSend)
            {
                ThrowOnNextSend = false;
                throw new InvalidOperationException("Simulated SMTP outage");
            }
            Sent.Add((recipientEmail, content));
            return Task.CompletedTask;
        }
    }

    private sealed class StubUser : ApplicationUser
    {
        public bool HasPasswordFlag { get; set; }
    }

    private sealed class InMemoryUserManager()
        : UserManager<ApplicationUser>(
            new NullUserStore(),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            new PasswordHasher<ApplicationUser>(),
            [],
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<UserManager<ApplicationUser>>.Instance)
    {
        private readonly Dictionary<int, ApplicationUser> _byId = [];
        private readonly Dictionary<string, List<string>> _roles = new(StringComparer.OrdinalIgnoreCase);
        private int _nextId = 100;

        public ApplicationUser Seed(ApplicationUser user, params string[] roles)
        {
            _byId[user.Id] = user;
            _roles[user.Email!] = [.. roles];
            return user;
        }

        public ApplicationUser Seed(StubUser user, params string[] roles)
        {
            _byId[user.Id] = user;
            _roles[user.Email!] = [.. roles];
            return user;
        }

        public ApplicationUser? FindByEmail(string email) =>
            _byId.Values.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase));

        public override Task<ApplicationUser?> FindByEmailAsync(string email) => Task.FromResult(FindByEmail(email));
        public override Task<ApplicationUser?> FindByIdAsync(string userId) =>
            Task.FromResult(int.TryParse(userId, out int id) && _byId.TryGetValue(id, out var u) ? u : null);

        public override Task<IdentityResult> CreateAsync(ApplicationUser user, string password)
        {
            user.Id = Interlocked.Increment(ref _nextId);
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            _byId[user.Id] = user;
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<IdentityResult> AddToRoleAsync(ApplicationUser user, string role)
        {
            var list = _roles.TryGetValue(user.Email!, out var existing) ? existing : (_roles[user.Email!] = []);
            if (!list.Contains(role, StringComparer.OrdinalIgnoreCase)) list.Add(role);
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<bool> IsInRoleAsync(ApplicationUser user, string role) =>
            Task.FromResult(user.Email is not null && _roles.TryGetValue(user.Email, out var r) && r.Contains(role, StringComparer.OrdinalIgnoreCase));

        public override Task<IList<string>> GetRolesAsync(ApplicationUser user) =>
            Task.FromResult<IList<string>>(user.Email is not null && _roles.TryGetValue(user.Email, out var r) ? r : []);

        public override Task<IdentityResult> UpdateAsync(ApplicationUser user) => Task.FromResult(IdentityResult.Success);
        public override Task<IdentityResult> UpdateSecurityStampAsync(ApplicationUser user) => Task.FromResult(IdentityResult.Success);
        public override Task<bool> IsLockedOutAsync(ApplicationUser user) => Task.FromResult(false);
        public override Task<IdentityResult> AccessFailedAsync(ApplicationUser user) => Task.FromResult(IdentityResult.Success);
        public override Task<IdentityResult> ResetAccessFailedCountAsync(ApplicationUser user) => Task.FromResult(IdentityResult.Success);
        public override Task<bool> HasPasswordAsync(ApplicationUser user) =>
            Task.FromResult(user is StubUser { HasPasswordFlag: true } || user.PasswordHash is not null);
        public override Task<bool> CheckPasswordAsync(ApplicationUser user, string password) =>
            Task.FromResult(password is "ValidPass#123" or "StrongPass#1234");
    }

    private sealed class StubSignInManager(UserManager<ApplicationUser> um, StubAuthService authService)
        : SignInManager<ApplicationUser>(
            um,
            new HttpContextAccessor(),
            new StubClaimsFactory(um),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<ApplicationUser>>.Instance,
            new StubSchemeProvider(),
            new DefaultUserConfirmation<ApplicationUser>())
    {
        public override async Task SignInAsync(ApplicationUser user, bool isPersistent, string? authenticationMethod = null) =>
            await authService.SignInAsync(new DefaultHttpContext(), IdentityConstants.ApplicationScheme, await CreateUserPrincipalAsync(user), null);

        public override Task RefreshSignInAsync(ApplicationUser user) => Task.CompletedTask;
    }

    private sealed class StubClaimsFactory(UserManager<ApplicationUser> um)
        : UserClaimsPrincipalFactory<ApplicationUser>(um, Microsoft.Extensions.Options.Options.Create(new IdentityOptions())) { }

    private sealed class StubAuthService : IAuthenticationService
    {
        public ClaimsPrincipal? SignedInPrincipal { get; private set; }
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            SignedInPrincipal = principal;
            return Task.CompletedTask;
        }
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private sealed class StubProfileRepo : IProviderProfileRepository
    {
        public Task<bool> IsActiveProviderAsync(int userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasProviderProfileAsync(int userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasNonSuspendedProviderProfileAsync(int userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class StubHostEnv : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Availync.Tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubSchemeProvider : IAuthenticationSchemeProvider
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

    private sealed class NullUserStore : IUserStore<ApplicationUser>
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
}

// Covers OTP issuance, verification, cooldowns, single-use enforcement, email-change flows, and transactional templates.
