namespace Availync.Data.Catalogue;

public interface IProviderPortfolioRepository
{
    Task<IReadOnlyList<ProviderPortfolioItem>> GetItemsAsync(
        int providerUserId,
        CancellationToken cancellationToken = default);

    Task<int> CreateItemAsync(
        int providerUserId,
        ProviderPortfolioWriteModel model,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateItemAsync(
        int providerUserId,
        int itemId,
        ProviderPortfolioWriteModel model,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteItemAsync(
        int providerUserId,
        int itemId,
        CancellationToken cancellationToken = default);
}
