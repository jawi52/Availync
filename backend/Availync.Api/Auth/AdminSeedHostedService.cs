using Availync.Identity;
using Microsoft.AspNetCore.Identity;

namespace Availync.Api.Auth;

public sealed class AdminSeedHostedService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<AdminSeedHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("AdminSeed:EnableStartupProvisioning"))
        {
            logger.LogInformation(
                "AdminSeed:EnableStartupProvisioning is disabled. Skipping automatic startup role and admin provisioning (database-safe mode).");
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        foreach (var roleName in new[] { "Customer", "Provider", "Admin" })
        {
            if (await roles.RoleExistsAsync(roleName))
                continue;

            var result = await roles.CreateAsync(new ApplicationRole(roleName));
            if (!result.Succeeded && !await roles.RoleExistsAsync(roleName))
            {
                throw new InvalidOperationException(
                    $"Could not create the {roleName} role: " +
                    string.Join("; ", result.Errors.Select(error => error.Code)));
            }
        }

        var seedEmail = configuration["AdminSeed:Email"]?.Trim();
        var seedPassword = configuration["AdminSeed:InitialPassword"];
        var seedName = configuration["AdminSeed:DisplayName"]?.Trim();

        if (string.IsNullOrWhiteSpace(seedEmail) || string.IsNullOrWhiteSpace(seedPassword))
        {
            logger.LogInformation(
                "Initial admin seed credentials are not configured (AdminSeed:Email / AdminSeed:InitialPassword). Skipping bootstrap admin provisioning.");
            return;
        }

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var existing = await users.FindByEmailAsync(seedEmail);
        if (existing is null)
        {
            var admin = new ApplicationUser
            {
                UserName = seedEmail,
                Email = seedEmail,
                EmailConfirmed = true,
                DisplayName = string.IsNullOrWhiteSpace(seedName) ? "Platform Administrator" : seedName,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
                TermsAcceptedAtUtc = DateTime.UtcNow
            };

            var createResult = await users.CreateAsync(admin, seedPassword);
            if (!createResult.Succeeded)
            {
                logger.LogWarning(
                    "Could not provision configured AdminSeed account: {Errors}",
                    string.Join("; ", createResult.Errors.Select(e => e.Code)));
                return;
            }

            await users.AddToRoleAsync(admin, "Admin");
            logger.LogInformation("Provisioned initial Administrator account (MFA enrollment required on first /admin/login).");
        }
        else if (!await users.IsInRoleAsync(existing, "Admin"))
        {
            logger.LogWarning(
                "AdminSeed:Email matches an existing non-admin account; refusing automatic role elevation. Grant Admin role explicitly via admin tooling.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
