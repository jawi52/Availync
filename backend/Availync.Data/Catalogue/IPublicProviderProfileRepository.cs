namespace Availync.Data.Catalogue;

public interface IPublicProviderProfileRepository
{
    Task<PublicProviderProfile?> GetPublicProfileAsync(
        int providerUserId,
        CancellationToken cancellationToken = default);
}
