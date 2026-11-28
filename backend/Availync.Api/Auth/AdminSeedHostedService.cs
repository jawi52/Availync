using Availync.Identity;
using Microsoft.AspNetCore.Identity;

namespace Availync.Api.Auth;

/// <summary>
/// Ensures logical roles exist. Admin identities are provisioned through the
/// configured Google email allow-list, never through a local password login.
/// </summary>
public sealed class AdminSeedHostedService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<AdminSeedHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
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

        if (string.IsNullOrWhiteSpace(configuration["AdminSeed:Email"]))
        {
            logger.LogWarning(
                "Admin Google email allow-list is not configured. Google sign-ins will not receive the Admin role.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
