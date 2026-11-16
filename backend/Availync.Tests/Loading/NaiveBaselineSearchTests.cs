using Availync.Benchmarks.Baseline;
using Availync.Core.Models;

namespace Availync.Tests.Loading;

public class NaiveBaselineSearchTests
{
    private readonly NaiveBaselineSearch _searchEngine = new();

    [Fact]
    public void Search_FiltersByCategory_Correctly()
    {
        var providers = new List<Provider>
        {
            CreateProvider(1, categoryId: 1, lat: 31.4697, lon: 74.2728),
            CreateProvider(2, categoryId: 2, lat: 31.4697, lon: 74.2728)
        };

        var query = new SearchQuery
        {
            CategoryId = 1,
            CustomerLatitude = 31.4697,
            CustomerLongitude = 74.2728,
            SearchRadiusKm = 10.0
        };

        var response = _searchEngine.Search(query, providers);

        Assert.Single(response.Results);
        Assert.Equal(1, response.Results[0].ProviderId);
    }

    [Fact]
    public void Search_FiltersBySkills_RequiresAllRequestedSkills()
    {
        var p1 = CreateProvider(1, categoryId: 1, lat: 31.4697, lon: 74.2728, skillIds: [1, 2, 3]);
        var p2 = CreateProvider(2, categoryId: 1, lat: 31.4697, lon: 74.2728, skillIds: [1]);

        var query = new SearchQuery
        {
            CategoryId = 1,
            RequiredSkillIds = [1, 2],
            CustomerLatitude = 31.4697,
            CustomerLongitude = 74.2728,
            SearchRadiusKm = 10.0
        };

        var response = _searchEngine.Search(query, [p1, p2]);

        Assert.Single(response.Results);
        Assert.Equal(1, response.Results[0].ProviderId);
    }

    [Fact]
    public void Search_EnforcesBothCustomerAndProviderRadii()
    {
        // Provider 1: 5.5 km away, radius 10 km -> PASSES
        var p1 = CreateProvider(1, categoryId: 1, lat: 31.5200, lon: 74.2728, serviceRadiusKm: 10.0);

        // Provider 2: 5.5 km away, radius 4 km -> FAILS (exceeds provider's radius)
        var p2 = CreateProvider(2, categoryId: 1, lat: 31.5200, lon: 74.2728, serviceRadiusKm: 4.0);

        // Provider 3: 15 km away, radius 20 km -> FAILS (exceeds customer's 10 km radius)
        var p3 = CreateProvider(3, categoryId: 1, lat: 31.6000, lon: 74.2728, serviceRadiusKm: 20.0);

        var query = new SearchQuery
        {
            CategoryId = 1,
            CustomerLatitude = 31.4697,
            CustomerLongitude = 74.2728,
            SearchRadiusKm = 10.0
        };

        var response = _searchEngine.Search(query, [p1, p2, p3]);

        Assert.Single(response.Results);
        Assert.Equal(1, response.Results[0].ProviderId);
    }

    [Fact]
    public void Search_FiltersAvailability_RejectsCollidingBookingsAndOffHours()
    {
        // Requested window: Monday 10:00 to 12:00 UTC (15:00 to 17:00 Pakistan time)
        var reqStart = new DateTime(2030, 6, 3, 10, 0, 0, DateTimeKind.Utc); // Monday
        var reqEnd = new DateTime(2030, 6, 3, 12, 0, 0, DateTimeKind.Utc);

        // Free provider
        var pFree = CreateProvider(1, categoryId: 1, lat: 31.4697, lon: 74.2728);
        pFree.WeeklyRules.Add(new WeeklyAvailabilityRule(1, 540, 1080)); // Monday 9am - 6pm PKT

        // Busy provider (already booked 11:00 to 13:00 UTC)
        var pBusy = CreateProvider(2, categoryId: 1, lat: 31.4697, lon: 74.2728);
        pBusy.WeeklyRules.Add(new WeeklyAvailabilityRule(1, 540, 1080));
        pBusy.BookedJobs.Add(new TimeInterval(
            new DateTime(2030, 6, 3, 11, 0, 0, DateTimeKind.Utc),
            new DateTime(2030, 6, 3, 13, 0, 0, DateTimeKind.Utc)
        ));

        // Off-hours provider (works only on Tuesdays)
        var pOff = CreateProvider(3, categoryId: 1, lat: 31.4697, lon: 74.2728);
        pOff.WeeklyRules.Add(new WeeklyAvailabilityRule(2, 540, 1080)); // Tuesday only

        var query = new SearchQuery
        {
            CategoryId = 1,
            CustomerLatitude = 31.4697,
            CustomerLongitude = 74.2728,
            SearchRadiusKm = 10.0,
            RequestedStartUtc = reqStart,
            RequestedEndUtc = reqEnd
        };

        var response = _searchEngine.Search(query, [pFree, pBusy, pOff]);

        Assert.Single(response.Results);
        Assert.Equal(1, response.Results[0].ProviderId);
    }

    [Fact]
    public void Search_FiltersByRatingAndExperience()
    {
        var pSenior = CreateProvider(1, categoryId: 1, lat: 31.4697, lon: 74.2728, ratingAvg: 4.8, experienceYears: 10);
        var pJunior = CreateProvider(2, categoryId: 1, lat: 31.4697, lon: 74.2728, ratingAvg: 4.0, experienceYears: 2);

        var query = new SearchQuery
        {
            CategoryId = 1,
            CustomerLatitude = 31.4697,
            CustomerLongitude = 74.2728,
            SearchRadiusKm = 10.0,
            MinRating = 4.5,
            MinExperienceYears = 5
        };

        var response = _searchEngine.Search(query, [pSenior, pJunior]);

        Assert.Single(response.Results);
        Assert.Equal(1, response.Results[0].ProviderId);
    }

    [Fact]
    public void Search_RanksTopK_Deterministically()
    {
        var pHigh = CreateProvider(1, categoryId: 1, lat: 31.4697, lon: 74.2728, ratingAvg: 4.9, completedJobs: 80);
        var pMedium = CreateProvider(2, categoryId: 1, lat: 31.4697, lon: 74.2728, ratingAvg: 4.2, completedJobs: 30);
        var pLow = CreateProvider(3, categoryId: 1, lat: 31.4697, lon: 74.2728, ratingAvg: 3.5, completedJobs: 5);

        var query = new SearchQuery
        {
            CategoryId = 1,
            CustomerLatitude = 31.4697,
            CustomerLongitude = 74.2728,
            SearchRadiusKm = 10.0,
            TopK = 2
        };

        var response = _searchEngine.Search(query, [pLow, pMedium, pHigh]);

        Assert.Equal(2, response.Results.Count);
        Assert.Equal(1, response.Results[0].ProviderId); // High rank
        Assert.Equal(2, response.Results[1].ProviderId); // Medium rank
        Assert.True(response.Results[0].RankingScore > response.Results[1].RankingScore);
    }

    private static Provider CreateProvider(
        int id,
        int categoryId,
        double lat,
        double lon,
        double serviceRadiusKm = 15.0,
        double ratingAvg = 4.5,
        int experienceYears = 5,
        int completedJobs = 20,
        int[]? skillIds = null)
    {
        var skills = skillIds != null ? new HashSet<int>(skillIds) : new HashSet<int> { 1, 2 };

        return new Provider
        {
            Id = id,
            Name = $"Provider #{id}",
            Latitude = lat,
            Longitude = lon,
            ServiceRadiusKm = serviceRadiusKm,
            RatingAvg = ratingAvg,
            ClaimedExperienceYears = experienceYears,
            CompletedJobs = completedJobs,
            ReviewCount = completedJobs / 2,
            Services = new Dictionary<int, ProviderServiceListing>
            {
                {
                    categoryId,
                    new ProviderServiceListing(
                        ProviderServiceId: id * 10,
                        CategoryId: categoryId,
                        Title: $"Service #{id}",
                        PriceModel: PricingModel.Fixed,
                        PriceAmount: 2000m,
                        SkillIds: skills
                    )
                }
            }
        };
    }
}
