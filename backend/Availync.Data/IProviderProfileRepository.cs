namespace Availync.Data;

public interface IProviderProfileRepository
{
    Task<bool> IsActiveProviderAsync(
        int userId,
        CancellationToken cancellationToken = default);

    Task<bool> HasProviderProfileAsync(
        int userId,
        CancellationToken cancellationToken = default);

    Task<bool> HasNonSuspendedProviderProfileAsync(
        int userId,
        CancellationToken cancellationToken = default);
}
