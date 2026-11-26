using Availync.Benchmarks.Baseline;
using Availync.Core.Models;
using Availync.Engine.Ranking;
using Availync.Engine.Search;
using Xunit;
using static Availync.Tests.Search.SearchTestKit;

namespace Availync.Tests.Search;

public class SearchPipelineBaselineComparisonTests
{
    [Fact]
    public void Seeded_randomized_search_matches_naive_baseline()
    {
        var random = new Random(20261127);

        var providers = Enumerable.Range(1, 80)
            .Select(id =>
            {
                int category = random.Next(1, 4);

                int[] skills = random.Next(4) switch
                {
                    0 => new[] { 1 },
                    1 => new[] { 2 },
                    2 => new[] { 1, 2 },
                    _ => new[] { 3 }
                };

                double latOffset = random.Next(-200, 201) / 1000.0;

                double rating = Math.Round(random.NextDouble() * 5.0, 1);

                int? years = random.Next(5) == 0
                    ? null
                    : random.Next(0, 11);

                decimal price = random.Next(100, 2501);

                return P(
                    id,
                    category: category,
                    latOffset: latOffset,
                    rating: rating,
                    reviews: random.Next(0, 101),
                    jobs: random.Next(0, 101),
                    years: years,
                    price: price,
                    skills: skills);
            })
            .ToArray();

        var snapshot = BuildSnapshot(providers);

        var pipeline = new SearchPipeline(
            new FakeAvailability(),
            new RankingEngine());

        var baseline = new NaiveBaselineSearch();

        for (int testCase = 1; testCase <= 40; testCase++)
        {
            int categoryId = random.Next(1, 4);

            int[] requiredSkills = random.Next(4) switch
            {
                0 => Array.Empty<int>(),
                1 => new[] { 1 },
                2 => new[] { 2 },
                _ => new[] { 1, 2 }
            };

            double radiusKm = random.Next(1, 19);

            var query = new SearchQuery
            {
                CategoryId = categoryId,
                RequiredSkillIds = new HashSet<int>(requiredSkills),
                CustomerLatitude = CustLat,
                CustomerLongitude = CustLon,
                SearchRadiusKm = radiusKm,
                TopK = 100,
                MinRating = random.Next(2, 5),
                MinExperienceYears = random.Next(0, 6),
                Budget = random.Next(300, 2001)
            };

            var pipelineOutcome = pipeline.Search(snapshot, query);
            var baselineOutcome = baseline.Search(query, providers);

            var pipelineIds = pipelineOutcome.Hits
                .Select(hit => hit.Match.ProviderId)
                .OrderBy(id => id)
                .ToArray();

            var baselineIds = baselineOutcome.Results
                .Select(result => result.ProviderId)
                .OrderBy(id => id)
                .ToArray();

            Assert.True(
                pipelineIds.SequenceEqual(baselineIds),
                $"Provider IDs differed in test case {testCase}. " +
                $"Category: {categoryId}, Radius: {radiusKm} km. " +
                $"Pipeline: [{string.Join(", ", pipelineIds)}]. " +
                $"Baseline: [{string.Join(", ", baselineIds)}].");

            // Compare the cumulative funnel counts for stages that
            // are present in the indexed pipeline.
            foreach (var stage in pipelineOutcome.Funnel)
            {
                string baselineStage = stage.Stage switch
                {
                    "Location" => "Spatial",
                    "MinRating" => "Rating",
                    "MinExperience" => "Experience",
                    _ => stage.Stage
                };

                var baselineCount = baselineOutcome.StageCounts
                    .SingleOrDefault(s => s.Stage == baselineStage);

                Assert.NotNull(baselineCount);

                Assert.True(
                    stage.CandidatesPassed == baselineCount!.CandidatesPassed,
                    $"Funnel count differed in test case {testCase}, " +
                    $"stage {stage.Stage}. " +
                    $"Pipeline count: {stage.CandidatesPassed}. " +
                    $"Baseline count: {baselineCount.CandidatesPassed}.");
            }
        }
    }
}