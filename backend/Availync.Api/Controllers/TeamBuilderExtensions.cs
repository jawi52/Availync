using Availync.Engine.TeamBuilder;

namespace Availync.Api.Extensions;

public static class TeamBuilderExtensions
{
    public static IServiceCollection AddAvailyncTeamBuilder(
        this IServiceCollection services)
    {
        services.AddSingleton<GreedyWeightedSetCover>();
        return services;
    }
}
