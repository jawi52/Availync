using System.Security.Claims;
using Availync.Api.Auth;
using Availync.Api.Extensions;
using Availync.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Threading.RateLimiting;

namespace Availync.Tests.Auth;

public sealed class PasswordResetServiceTests
{
    [Fact]
    public async Task Unknown_and_known_emails_receive_the_same_generic_response()
    {
        var manager = new FakeUserManager();
        var sender = new FakeResetEmailSender();
        var service = CreateService(manager, sender);
        var controller = new PasswordResetController(service);

        manager.User = null;
        var unknown = await controller.ForgotPassword(
            new ForgotPasswordRequest("unknown@example.com"),
            CancellationToken.None);

        var knownUser = EligibleUser();
        knownUser.Email = "known@example.com";
        knownUser.UserName = "known@example.com";
        manager.User = knownUser;

        var known = await controller.ForgotPassword(
            new ForgotPasswordRequest("known@example.com"),
            CancellationToken.None);

        var unknownResult = Assert.IsAssignableFrom<IStatusCodeActionResult>(unknown);
        var knownResult = Assert.IsAssignableFrom<IStatusCodeActionResult>(known);

        Assert.Equal(202, unknownResult.StatusCode);
        Assert.Equal(202, knownResult.StatusCode);
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(
                Assert.IsAssignableFrom<ObjectResult>(unknown).Value),
            System.Text.Json.JsonSerializer.Serialize(
                Assert.IsAssignableFrom<ObjectResult>(known).Value));
        Assert.Single(sender.ResetLinks);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Inactive_or_unconfirmed_accounts_do_not_receive_reset_links(
        bool emailConfirmed,
        bool isActive)
    {
        var manager = new FakeUserManager
        {
            User = new ApplicationUser
            {
                Id = 12,
                Email = "person@example.com",
                EmailConfirmed = emailConfirmed,
                IsActive = isActive
            }
        };
        var sender = new FakeResetEmailSender();
        var service = CreateService(manager, sender);

        await service.SendResetLinkIfEligibleAsync("person@example.com");

        Assert.Empty(sender.ResetLinks);
    }

    [Fact]
    public async Task Expired_identity_token_is_rejected()
    {
        var manager = new FakeUserManager
        {
            User = EligibleUser(),
            TokenExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1)
        };
        var service = CreateService(manager, new FakeResetEmailSender());

        var result = await service.ResetAsync(ResetRequest());

        Assert.Equal(PasswordResetOutcome.InvalidRequest, result);
        Assert.Equal(0, manager.SecurityStampUpdates);
    }

    [Fact]
    public async Task Successfully_used_token_cannot_be_reused()
    {
        var manager = new FakeUserManager
        {
            User = EligibleUser(),
            TokenExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(30)
        };
        var service = CreateService(manager, new FakeResetEmailSender());

        var first = await service.ResetAsync(ResetRequest());
        var second = await service.ResetAsync(ResetRequest());

        Assert.Equal(PasswordResetOutcome.Succeeded, first);
        Assert.Equal(PasswordResetOutcome.InvalidRequest, second);
        Assert.Equal(1, manager.SecurityStampUpdates);
    }

    [Fact]
    public async Task Successful_reset_rotates_the_security_stamp()
    {
        var user = EligibleUser();
        string oldStamp = user.SecurityStamp!;
        var manager = new FakeUserManager
        {
            User = user,
            TokenExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(30)
        };
        var service = CreateService(manager, new FakeResetEmailSender());

        var result = await service.ResetAsync(ResetRequest());

        Assert.Equal(PasswordResetOutcome.Succeeded, result);
        Assert.NotEqual(oldStamp, user.SecurityStamp);
        Assert.Equal(1, manager.SecurityStampUpdates);
    }

    [Fact]
    public void Password_reset_rate_limit_allows_five_requests_then_rejects_the_sixth()
    {
        var options = PasswordResetExtensions.CreatePasswordResetLimiterOptions();
        options.AutoReplenishment = false;
        using var limiter = new FixedWindowRateLimiter(options);

        for (int i = 0; i < 5; i++)
        {
            using var acquired = limiter.AttemptAcquire();
            Assert.True(acquired.IsAcquired);
        }

        using var rejected = limiter.AttemptAcquire();
        Assert.False(rejected.IsAcquired);
    }

    [Fact]
    public void Resend_confirmation_cooldown_allows_again_after_sixty_seconds()
    {
        var cooldown = new ConfirmationCooldown();
        var now = DateTimeOffset.UtcNow;

        Assert.True(cooldown.TryAcquire("USER@EXAMPLE.COM", now));
        Assert.False(cooldown.TryAcquire("user@example.com", now.AddSeconds(30)));
        Assert.True(cooldown.TryAcquire("user@example.com", now.AddSeconds(61)));
    }

    [Fact]
    public void Controller_uses_the_dedicated_rate_limit_policy()
    {
        var attribute = typeof(PasswordResetController)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute), true)
            .Cast<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()
            .Single();

        Assert.Equal(
            PasswordResetExtensions.PasswordResetRateLimitPolicy,
            attribute.PolicyName);
    }


    [Fact]
    public void Email_sender_is_selected_by_configuration_without_changing_reset_service()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Email:Provider"] = "Console"
            })
            .Build();

        services.AddAvailyncPasswordReset(
            configuration,
            new TestHostEnvironment());

        using var provider = services.BuildServiceProvider();
        var confirmationSender = provider.GetRequiredService<IEmailSender>();
        var resetSender = provider.GetRequiredService<IPasswordResetEmailSender>();

        Assert.IsType<ConsoleAuthEmailSender>(confirmationSender);
        Assert.Same(confirmationSender, resetSender);
    }

    [Fact]
    public void Smtp_provider_can_replace_console_sender_through_configuration()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Email:Provider"] = "Smtp",
                ["Email:Host"] = "smtp.example.test",
                ["Email:Port"] = "587",
                ["Email:User"] = "demo@example.test",
                ["Email:Password"] = "not-a-real-password",
                ["Email:FromAddress"] = "demo@example.test"
            })
            .Build();

        services.AddAvailyncPasswordReset(
            configuration,
            new TestHostEnvironment { EnvironmentName = "Production" });

        using var provider = services.BuildServiceProvider();

        Assert.IsType<SmtpAuthEmailSender>(
            provider.GetRequiredService<IEmailSender>());
        Assert.IsType<SmtpAuthEmailSender>(
            provider.GetRequiredService<IPasswordResetEmailSender>());
    }

    private sealed class TestHostEnvironment : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } =
            Microsoft.Extensions.Hosting.Environments.Development;
        public string ApplicationName { get; set; } = "Availync.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private static PasswordResetService CreateService(
        FakeUserManager manager,
        FakeResetEmailSender sender)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Frontend:BaseUrl"] = "https://localhost:5173"
            })
            .Build();

        return new PasswordResetService(
            manager,
            sender,
            configuration,
            NullLogger<PasswordResetService>.Instance);
    }

    private static ApplicationUser EligibleUser() => new()
    {
        Id = 42,
        Email = "person@example.com",
        UserName = "person@example.com",
        DisplayName = "Test Person",
        EmailConfirmed = true,
        IsActive = true,
        SecurityStamp = "old-security-stamp"
    };

    private static ResetPasswordRequest ResetRequest() => new(
        42,
        EncodeToken("valid-reset-token"),
        "A-new-strong-password-123",
        "A-new-strong-password-123");

    private static string EncodeToken(string token) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(token))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class FakeResetEmailSender : IPasswordResetEmailSender
    {
        public List<string> ResetLinks { get; } = new();

        public Task SendPasswordResetEmailAsync(
            string email,
            string displayName,
            string resetLink,
            CancellationToken cancellationToken = default)
        {
            ResetLinks.Add(resetLink);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeUserManager : UserManager<ApplicationUser>
    {
        private bool _tokenUsed;

        public ApplicationUser? User { get; set; }
        public DateTimeOffset TokenExpiresAtUtc { get; set; } =
            DateTimeOffset.UtcNow.AddHours(1);
        public int SecurityStampUpdates { get; private set; }

        public FakeUserManager()
            : base(
                new EmptyUserStore(),
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                new PasswordHasher<ApplicationUser>(),
                Array.Empty<IUserValidator<ApplicationUser>>(),
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                new ServiceCollection().BuildServiceProvider(),
                NullLogger<UserManager<ApplicationUser>>.Instance)
        {
        }

        public override Task<ApplicationUser?> FindByEmailAsync(string email) =>
            Task.FromResult(
                User is not null &&
                string.Equals(User.Email, email, StringComparison.OrdinalIgnoreCase)
                    ? User
                    : null);

        public override Task<ApplicationUser?> FindByIdAsync(string userId) =>
            Task.FromResult(
                User is not null && User.Id.ToString() == userId
                    ? User
                    : null);

        public override Task<string> GeneratePasswordResetTokenAsync(
            ApplicationUser user) =>
            Task.FromResult("valid-reset-token");

        public override Task<IdentityResult> ResetPasswordAsync(
            ApplicationUser user,
            string token,
            string newPassword)
        {
            if (token != "valid-reset-token" ||
                _tokenUsed ||
                DateTimeOffset.UtcNow >= TokenExpiresAtUtc)
            {
                return Task.FromResult(IdentityResult.Failed(
                    new IdentityError { Description = "Invalid token." }));
            }

            _tokenUsed = true;
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<IdentityResult> UpdateSecurityStampAsync(
            ApplicationUser user)
        {
            SecurityStampUpdates++;
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            return Task.FromResult(IdentityResult.Success);
        }
    }

    private sealed class EmptyUserStore : IUserStore<ApplicationUser>
    {
        public void Dispose() { }

        public Task<string> GetUserIdAsync(
            ApplicationUser user,
            CancellationToken cancellationToken) =>
            Task.FromResult(user.Id.ToString());

        public Task<string?> GetUserNameAsync(
            ApplicationUser user,
            CancellationToken cancellationToken) =>
            Task.FromResult(user.UserName);

        public Task SetUserNameAsync(
            ApplicationUser user,
            string? userName,
            CancellationToken cancellationToken)
        {
            user.UserName = userName;
            return Task.CompletedTask;
        }

        public Task<string?> GetNormalizedUserNameAsync(
            ApplicationUser user,
            CancellationToken cancellationToken) =>
            Task.FromResult(user.NormalizedUserName);

        public Task SetNormalizedUserNameAsync(
            ApplicationUser user,
            string? normalizedName,
            CancellationToken cancellationToken)
        {
            user.NormalizedUserName = normalizedName;
            return Task.CompletedTask;
        }

        public Task<IdentityResult> CreateAsync(
            ApplicationUser user,
            CancellationToken cancellationToken) =>
            Task.FromResult(IdentityResult.Success);

        public Task<IdentityResult> UpdateAsync(
            ApplicationUser user,
            CancellationToken cancellationToken) =>
            Task.FromResult(IdentityResult.Success);

        public Task<IdentityResult> DeleteAsync(
            ApplicationUser user,
            CancellationToken cancellationToken) =>
            Task.FromResult(IdentityResult.Success);

        public Task<ApplicationUser?> FindByIdAsync(
            string userId,
            CancellationToken cancellationToken) =>
            Task.FromResult<ApplicationUser?>(null);

        public Task<ApplicationUser?> FindByNameAsync(
            string normalizedUserName,
            CancellationToken cancellationToken) =>
            Task.FromResult<ApplicationUser?>(null);
    }
}
