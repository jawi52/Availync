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
        string? email = configuration["AdminSeed:Email"];
        string? password = configuration["AdminSeed:Password"];

        await using var scope = scopeFactory.CreateAsyncScope();

        var roles = scope.ServiceProvider
            .GetRequiredService<RoleManager<ApplicationRole>>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        if (!await roles.RoleExistsAsync("Admin"))
        {
            var roleResult = await roles.CreateAsync(
                new ApplicationRole("Admin"));

            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "Could not create the Admin role: " +
                    string.Join("; ", roleResult.Errors.Select(e => e.Code)));
            }
        }

        var existingAdmins = await users.GetUsersInRoleAsync("Admin");

        if (existingAdmins.Count > 0)
            return;

        if (string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(password))
        {
            logger.LogInformation(
                "Admin user seeding skipped because AdminSeed credentials are not configured.");

            return;
        }

        var user = await users.FindByEmailAsync(email);

        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = "Availync Administrator",
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            };

            var create = await users.CreateAsync(user, password);

            if (!create.Succeeded)
            {
                throw new InvalidOperationException(
                    "Could not seed the configured administrator: " +
                    string.Join("; ", create.Errors.Select(e => e.Code)));
            }
        }

        if (!user.IsActive || !user.EmailConfirmed)
        {
            user.IsActive = true;
            user.EmailConfirmed = true;

            var update = await users.UpdateAsync(user);

            if (!update.Succeeded)
            {
                throw new InvalidOperationException(
                    "Could not activate the configured administrator: " +
                    string.Join("; ", update.Errors.Select(e => e.Code)));
            }
        }

        var addRole = await users.AddToRoleAsync(user, "Admin");

        if (!addRole.Succeeded)
        {
            throw new InvalidOperationException(
                "Could not assign the Admin role: " +
                string.Join("; ", addRole.Errors.Select(e => e.Code)));
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}