using Availync.Benchmarks.Baseline;
using Availync.Benchmarks.Generation;
using Availync.Benchmarks.Harness;
using Availync.Benchmarks.Indexed;
using Availync.Core.Models;

namespace Availync.Tests.Benchmarks;

public class BenchmarkCorrectnessTests
{
    [Fact]
    public void NaiveAndIndexedEngines_ProduceIdenticalTopKResults_AcrossStandardQueries()
    {
        var providers = SyntheticDataGenerator.Generate(1_000, 123);

        var baseline = new NaiveBaselineSearch();
        var indexed = new IndexedSearchEngine();
        indexed.Index(providers);

        var queryMix = BenchmarkRunner.BuildStandardQueryMix();

        foreach (var query in queryMix)
        {
            var bResp = baseline.Search(query, providers);
            var iResp = indexed.Search(query);

            Assert.Equal(bResp.Results.Count, iResp.Results.Count);

            for (int i = 0; i < bResp.Results.Count; i++)
            {
                Assert.Equal(bResp.Results[i].ProviderId, iResp.Results[i].ProviderId);
                Assert.Equal(bResp.Results[i].RankingScore, iResp.Results[i].RankingScore, precision: 3);
            }
        }
    }

    [Fact]
    public void DynamicUpdates_ReflectAccuratelyInIndexedSearch()
    {
        var providers = SyntheticDataGenerator.Generate(100, 456);

        var indexed = new IndexedSearchEngine();
        indexed.Index(providers);

        var target = providers[0];
        Assert.Equal(100, indexed.ProviderCount);

        indexed.Remove(target.Id);
        Assert.Equal(99, indexed.ProviderCount);

        indexed.Insert(target);
        Assert.Equal(100, indexed.ProviderCount);
    }

    [Fact]
    public void ProductionPipelineEngine_ProducesMatchingCandidates_WithNaiveBaseline()
    {
        var providers = SyntheticDataGenerator.Generate(100, 789);
        var baseline = new NaiveBaselineSearch();
        var pipeline = new ProductionPipelineSearchEngine();
        pipeline.Index(providers);

        var query = new SearchQuery
        {
            CategoryId = 1,
            CustomerLatitude = 31.5204,
            CustomerLongitude = 74.3587,
            SearchRadiusKm = 10.0,
            MinRating = 3.5,
            TopK = 100
        };

        var bResp = baseline.Search(query, providers);
        var pResp = pipeline.Search(query);

        var bIds = bResp.Results.Select(r => r.ProviderId).OrderBy(id => id).ToList();
        var pIds = pResp.Results.Select(r => r.ProviderId).OrderBy(id => id).ToList();

        Assert.Equal(bIds, pIds);
    }
}
