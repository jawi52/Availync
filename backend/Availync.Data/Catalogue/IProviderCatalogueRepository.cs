namespace Availync.Data.Catalogue;

public interface IProviderCatalogueRepository
{
    Task<ProviderProfileDetails?> GetProfileAsync(
        int providerUserId,
        CancellationToken cancellationToken = default);

    Task<string> SaveProfileAsync(
        int providerUserId,
        ProviderProfileWriteModel model,
        CancellationToken cancellationToken = default);
}
