namespace Availync.Data.Catalogue;

public interface IProviderListingRepository
{
    Task<IReadOnlyList<ProviderListing>> GetListingsAsync(
        int providerUserId,
        CancellationToken cancellationToken = default);

    Task<int> CreateListingAsync(
        int providerUserId,
        ProviderListingWriteModel model,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateListingAsync(
        int providerUserId,
        int listingId,
        ProviderListingWriteModel model,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteListingAsync(
        int providerUserId,
        int listingId,
        CancellationToken cancellationToken = default);
}
