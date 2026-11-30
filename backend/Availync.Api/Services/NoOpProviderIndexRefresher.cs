namespace Availync.Api.Services;

public sealed class NoOpProviderIndexRefresher
    : IProviderIndexRefresher
{
    public Task RefreshProviderAsync(int providerId)
    {

        return Task.CompletedTask;
    }
}
