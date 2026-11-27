namespace Availync.Data.Catalogue;

public interface IProviderCatalogueRepository
{
    Task<string> SaveProfileAsync(
        int providerUserId,
        ProviderProfileWriteModel model,
        CancellationToken cancellationToken = default);
}