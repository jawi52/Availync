using Availync.Benchmarks.Generation;

namespace Availync.Tests.Loading;

public class SyntheticDataGeneratorTests
{
    [Fact]
    public void Generate_WithSameSeed_IsStrictlyDeterministic()
    {
        const int count = 500;
        const int seed = 98765;

        // Act: Generate twice with the exact same seed
        var dataset1 = SyntheticDataGenerator.Generate(count, seed);
        var dataset2 = SyntheticDataGenerator.Generate(count, seed);

        // Assert: Every single property must be identical
        Assert.Equal(count, dataset1.Count);
        Assert.Equal(count, dataset2.Count);

        for (int i = 0; i < count; i++)
        {
            var p1 = dataset1[i];
            var p2 = dataset2[i];

            Assert.Equal(p1.Id, p2.Id);
            Assert.Equal(p1.Name, p2.Name);
            Assert.Equal(p1.Latitude, p2.Latitude);
            Assert.Equal(p1.Longitude, p2.Longitude);
            Assert.Equal(p1.ServiceRadiusKm, p2.ServiceRadiusKm);
            Assert.Equal(p1.ClaimedExperienceYears, p2.ClaimedExperienceYears);
            Assert.Equal(p1.CompletedJobs, p2.CompletedJobs);
            Assert.Equal(p1.RatingAvg, p2.RatingAvg);
            Assert.Equal(p1.ReviewCount, p2.ReviewCount);
            Assert.Equal(p1.PortfolioCount, p2.PortfolioCount);

            Assert.Equal(p1.Services.Count, p2.Services.Count);
            foreach (var kvp in p1.Services)
            {
                Assert.True(p2.Services.ContainsKey(kvp.Key));
                var s1 = kvp.Value;
                var s2 = p2.Services[kvp.Key];
                Assert.Equal(s1.PriceModel, s2.PriceModel);
                Assert.Equal(s1.PriceAmount, s2.PriceAmount);
                Assert.Equal(s1.SkillIds.Count, s2.SkillIds.Count);
                Assert.True(s1.SkillIds.SetEquals(s2.SkillIds));
            }

            Assert.Equal(p1.WeeklyRules.Count, p2.WeeklyRules.Count);
            Assert.Equal(p1.Exceptions.Count, p2.Exceptions.Count);
            Assert.Equal(p1.BookedJobs.Count, p2.BookedJobs.Count);
        }
    }

    [Fact]
    public void Generate_WithDifferentSeeds_ProducesDistinctDatasets()
    {
        var datasetA = SyntheticDataGenerator.Generate(100, seed: 111);
        var datasetB = SyntheticDataGenerator.Generate(100, seed: 222);

        // Coordinate positions should differ across different seeds
        Assert.NotEqual(datasetA[0].Latitude, datasetB[0].Latitude);
        Assert.NotEqual(datasetA[0].Name, datasetB[0].Name);
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(10_000)]
    public void Generate_RespectsRequestedCount(int requestedCount)
    {
        var providers = SyntheticDataGenerator.Generate(requestedCount, seed: 42);
        Assert.Equal(requestedCount, providers.Count);
    }

    [Fact]
    public void Generate_SpatialCoordinates_AreWithinLahoreMetropolitanBounds()
    {
        var providers = SyntheticDataGenerator.Generate(200, seed: 42);

        foreach (var p in providers)
        {
            // Lahore latitude bounds: approx 31.2 to 31.7
            Assert.InRange(p.Latitude, 31.20, 31.70);
            // Lahore longitude bounds: approx 74.0 to 74.55
            Assert.InRange(p.Longitude, 74.00, 74.55);
            Assert.InRange(p.ServiceRadiusKm, 5.0, 30.0);
        }
    }

    [Fact]
    public void Generate_ExhibitsSkewedCategoryDistribution()
    {
        // High-demand categories (Electrician = 1, Plumber = 2, AC = 3) should dominate
        var providers = SyntheticDataGenerator.Generate(1_000, seed: 42);

        int topCategoriesCount = providers.Count(p =>
            p.Services.ContainsKey(1) || p.Services.ContainsKey(2) || p.Services.ContainsKey(3));

        double topRatio = (double)topCategoriesCount / providers.Count;

        // Top 3 categories should represent more than 50% of the market
        Assert.True(topRatio > 0.50, $"Top categories ratio was {topRatio:P1}, expected > 50%");
    }
}
