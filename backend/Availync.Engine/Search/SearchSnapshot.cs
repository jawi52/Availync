using Availync.Core.Contracts;
using Availync.Core.Models;

namespace Availync.Engine.Search;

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

    public IReadOnlyDictionary<int, Provider> Providers { get; }
}
