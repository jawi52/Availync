using Availync.Core.Contracts;
using Availync.Core.Models;

namespace Availync.Engine.Search;

/// <summary>
/// Everything one search reads, bundled together. Searches never change it.
/// To update providers, the engine host builds a NEW snapshot and swaps it in (U3), so a search
/// can never see a half-updated index. The grid has no lock of its own, which is why this matters.
/// </summary>
public sealed class SearchSnapshot
{
    public SearchSnapshot(
        IServiceIndex serviceIndex,
        ISpatialIndex spatialIndex,
        IReadOnlyDictionary<int, Provider> providers)
    {
        ServiceIndex = serviceIndex ?? throw new ArgumentNullException(nameof(serviceIndex));
        SpatialIndex = spatialIndex ?? throw new ArgumentNullException(nameof(spatialIndex));
        Providers = providers ?? throw new ArgumentNullException(nameof(providers));
    }

    public IServiceIndex ServiceIndex { get; }
    public ISpatialIndex SpatialIndex { get; }

    /// <summary>The full Provider objects, by id. The indexes only hold ids.</summary>
    public IReadOnlyDictionary<int, Provider> Providers { get; }
}