using Availync.Api.Auth;
using Microsoft.Extensions.DependencyInjection;

namespace Availync.Api.Extensions;

public static class AuthExtensions
{
    public static IServiceCollection AddAvailyncAuth(this IServiceCollection services)
    {
        // Cookie authentication, Identity, and policies will be wired up here -_-.
        return services;
    }
}