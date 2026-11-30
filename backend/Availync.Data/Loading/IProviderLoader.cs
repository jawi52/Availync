using Availync.Core.Models;

namespace Availync.Data.Loading;

public interface IProviderLoader
{

    Task<IReadOnlyList<Provider>> LoadAllAsync(CancellationToken cancellationToken = default);

    Task<Provider?> LoadOneAsync(int providerId, CancellationToken cancellationToken = default);
}
