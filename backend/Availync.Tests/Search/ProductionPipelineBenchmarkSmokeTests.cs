using Availync.Benchmarks.Baseline;
using Availync.Benchmarks.Generation;
using Availync.Benchmarks.Indexed;
using Availync.Core.Models;
using Availync.Engine.Availability;
using Availync.Engine.Ranking;
using Availync.Engine.Spatial;

namespace Availync.Tests.Search;

public sealed class ProductionPipelineBenchmarkSmokeTests
{
    [Fact]
    public void ProductionPipelineSearchEngine_MatchesNaiveCandidateSetsAndBruteForceTopK()
    {
        var providers = SyntheticDataGenerator.Generate(150, seed: 20261226);
        var prodEngine = new ProductionPipelineSearchEngine();
        prodEngine.Index(providers);

        var baseline = new NaiveBaselineSearch();
        var availability = new AvailabilityChecker();
        var ranker = new RankingEngine();
        var rng = new Random(20261226);

        for (int i = 0; i < 30; i++)
        {
            int categoryId = rng.Next(1, 5);
            double lat = 31.46 + rng.NextDouble() * 0.12;
            double lon = 74.26 + rng.NextDouble() * 0.14;
            double radiusKm = rng.Next(3, 18);
            bool withWindow = rng.Next(2) == 0;
            DateTime? startUtc = withWindow ? new DateTime(2026, 12, 1, rng.Next(4, 11), 0, 0, DateTimeKind.Utc) : null;
            DateTime? endUtc = withWindow ? startUtc!.Value.AddHours(2) : null;
            decimal? budget = rng.Next(2) == 0 ? rng.Next(1500, 5001) : null;
            double? minRating = rng.Next(2) == 0 ? Math.Round(3.5 + rng.NextDouble() * 1.2, 1) : null;
            int? minExp = rng.Next(2) == 0 ? rng.Next(1, 10) : null;

            var wideQuery = new SearchQuery
            {
                CategoryId = categoryId,
                RequiredSkillIds = [],
                CustomerLatitude = lat,
                CustomerLongitude = lon,
                SearchRadiusKm = radiusKm,
                RequestedStartUtc = startUtc,
                RequestedEndUtc = endUtc,
                Budget = budget,
                MinRating = minRating,
                MinExperienceYears = minExp,
                TopK = 100
            };

            // 1. Verify full candidate-set equivalence against NaiveBaselineSearch
            var baseCount = baseline.Search(wideQuery, providers).StageCounts.Last().CandidatesPassed;
            var prodWide = prodEngine.Search(wideQuery);
            var prodCount = prodWide.StageCounts.Last().CandidatesPassed;
            Assert.Equal(baseCount, prodCount);

            // 2. Verify Top-10 order under Bayesian RankingEngine matches brute-force scan 100%
            var top10Query = new SearchQuery
            {
                CategoryId = categoryId,
                RequiredSkillIds = [],
                CustomerLatitude = lat,
                CustomerLongitude = lon,
                SearchRadiusKm = radiusKm,
                RequestedStartUtc = startUtc,
                RequestedEndUtc = endUtc,
                Budget = budget,
                MinRating = minRating,
                MinExperienceYears = minExp,
                TopK = 10
            };

            var bruteSurvivors = providers.Where(p =>
            {
                if (!p.Services.TryGetValue(categoryId, out var svc)) return false;
                if (!GeographicEligibility.IsEligible(lat, lon, radiusKm, p.Latitude, p.Longitude, p.ServiceRadiusKm, out _)) return false;
                if (startUtc.HasValue && endUtc.HasValue && !availability.IsAvailable(p, startUtc.Value, endUtc.Value)) return false;
                if (minRating.HasValue && p.RatingAvg < minRating.Value) return false;
                if (minExp.HasValue && (p.ClaimedExperienceYears ?? 0) < minExp.Value) return false;
                if (budget.HasValue && BudgetClassifier.Classify(svc, budget) == BudgetStatus.OverBudget) return false;
                return true;
            });

            var bruteTopIds = ranker.Search(top10Query, bruteSurvivors).Results.Select(r => r.ProviderId).ToArray();
            var prodTopIds = prodEngine.Search(top10Query).Results.Select(r => r.ProviderId).ToArray();

            Assert.Equal(bruteTopIds, prodTopIds);
        }
    }
}
