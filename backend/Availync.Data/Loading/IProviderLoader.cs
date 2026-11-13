using Availync.Core.Models;

namespace Availync.Data.Loading;

/// <summary>
/// Contract for loading provider data from SQL Server into in-memory Core domain models.
/// Designed for high-throughput batch retrieval with zero N+1 database queries.
/// </summary>
public interface IProviderLoader
{
    /// <summary>
    /// Loads all active providers into memory with complete listings, skills, weekly rules, exceptions,
    /// and active booked job intervals.
    /// </summary>
    Task<IReadOnlyList<Provider>> LoadAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads a single active provider by ID. Used to refresh the in-memory engine when a provider's
    /// profile, service, availability, or booking state changes.
    /// Returns null if the provider is not found or is not in 'Active' status.
    /// </summary>
    Task<Provider?> LoadOneAsync(int providerId, CancellationToken cancellationToken = default);
}
