namespace Availync.Api.Services;

public sealed class NoOpProviderIndexRefresher
    : IProviderIndexRefresher
{
    public Task RefreshProviderAsync(int providerId)
    {
        // Temporary implementation.
        // The engine host will replace this with a real index refresh.
        return Task.CompletedTask;
    }
}