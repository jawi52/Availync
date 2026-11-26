using Availync.Core.Models;
using Availync.Engine.Ranking;
using Xunit;

namespace Availync.Tests.Ranking;

public class RankingEngineCoordinateTests
{
    private const int Category = 1;

    private static Provider Make(int id, double lat, double lon)
    {
        var p = new Provider
        {
            Id = id,
            Name = "P" + id,
            Latitude = lat,
            Longitude = lon,
            RatingAvg = 4,
            ReviewCount = 5,
            CompletedJobs = 5
        };
        p.Services[Category] = new ProviderServiceListing(id, Category, "S", PricingModel.Fixed,
            500, new HashSet<int> { 1 });
        return p;
    }

    private static SearchQuery Query(double lat = 31.5204, double lon = 74.3587) => new()
    {
        CategoryId = Category,
        RequiredSkillIds = new HashSet<int> { 1 },
        CustomerLatitude = lat,
        CustomerLongitude = lon,
        SearchRadiusKm = 10,
        TopK = 10
    };

    [Fact]
    public void Provider_with_invalid_coordinates_is_skipped_and_others_still_ranked()
    {
        var good = Make(1, 31.53, 74.36);
        var badLat = Make(2, 95.0, 74.36);          // latitude above 90
        var badNaN = Make(3, double.NaN, 74.36);    // not a number

        var results = new RankingEngine().Search(Query(), new[] { good, badLat, badNaN }).Results;

        Assert.Single(results);
        Assert.Equal(1, results[0].ProviderId);
    }

    [Fact]
    public void Invalid_customer_coordinates_throw_instead_of_returning_nothing()
    {
        var engine = new RankingEngine();
        Assert.Throws<ArgumentOutOfRangeException>(
            () => engine.Search(Query(lat: 200), new[] { Make(1, 31.53, 74.36) }));
    }

    [Fact]
    public void Distance_matches_the_shared_haversine()
    {
        var p = Make(1, 31.5204 + 0.05, 74.3587);   // about 5.56 km north
        var shown = new RankingEngine().Search(Query(), new[] { p }).Results[0].DistanceKm;
        var expected = Availync.Engine.Spatial.HaversineDistance.CalculateKm(31.5204, 74.3587, 31.5704, 74.3587);
        Assert.Equal(Math.Round(expected, 2), shown);
    }
}