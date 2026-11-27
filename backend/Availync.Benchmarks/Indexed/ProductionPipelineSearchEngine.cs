using Availync.Benchmarks.Baseline;
using Availync.Core.Contracts;
using Availync.Core.Models;
using Availync.Engine.Indexing;
using Availync.Engine.Ranking;
using Availync.Engine.Search;
using Availync.Engine.Spatial;

namespace Availync.Benchmarks.Indexed;

public sealed class ProductionPipelineSearchEngine : IRankingEngine
{
    private readonly SearchPipeline _pipeline;
    private SearchSnapshot? _snapshot;
    private readonly ProviderServiceIndex _serviceIndex = new();
    private readonly UniformSpatialGrid _spatialGrid = new();
    private readonly Dictionary<int, Provider> _providers = new();

    public ProductionPipelineSearchEngine()
    {
        _pipeline = new SearchPipeline(
            new PipelineBenchmarkAvailabilityChecker(),
            new RankingEngine(),
            new SearchPipelineOptions { ComputeIndependentCounts = false });
    }

    public void Index(IEnumerable<Provider> providers)
    {
        foreach (var p in providers)
        {
            _providers[p.Id] = p;
            foreach (var (categoryId, listing) in p.Services)
            {
                _serviceIndex.IndexProvider(p.Id, categoryId, listing.SkillIds);
            }
            _spatialGrid.Insert(p.Id, p.Latitude, p.Longitude);
        }

        _snapshot = new SearchSnapshot(_serviceIndex, _spatialGrid, _providers);
    }

    public SearchResponse Search(SearchQuery query, IEnumerable<Provider> candidates)
    {
        return Search(query);
    }

    public SearchResponse Search(SearchQuery query)
    {
        if (_snapshot is null)
        {
            throw new InvalidOperationException("Index must be populated before searching.");
        }

        var outcome = _pipeline.Search(_snapshot, query);
        return outcome.ToSearchResponse();
    }

    private sealed class PipelineBenchmarkAvailabilityChecker : IAvailabilityChecker
    {
        public bool IsAvailable(Provider provider, DateTime requestedStartUtc, DateTime requestedEndUtc)
        {
            return NaiveBaselineSearch.IsProviderAvailable(provider, requestedStartUtc, requestedEndUtc);
        }
    }
}
