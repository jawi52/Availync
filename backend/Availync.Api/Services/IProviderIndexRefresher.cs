namespace Availync.Api.Services;

public interface IProviderIndexRefresher
{
    Task RefreshProviderAsync(int providerId);
}
