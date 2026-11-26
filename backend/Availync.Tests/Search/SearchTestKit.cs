using Availync.Core.Contracts;
using Availync.Core.Models;
using Availync.Engine.Indexing;
using Availync.Engine.Search;
using Availync.Engine.Spatial;

namespace Availync.Tests.Search;

/// <summary>Shared test data for the search tests. Uses the REAL index and grid.</summary>
internal static class SearchTestKit
{
    public const double CustLat = 31.5204, CustLon = 74.3587;
    public static readonly DateTime Start = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    // FAKE: Uzair's real IAvailabilityChecker is not merged yet. This one blocks the listed ids
    // and counts how often it is asked. Replace with the real checker when it lands.
    public sealed class FakeAvailability : IAvailabilityChecker
    {
        private readonly HashSet<int> _unavailable;
        public int Calls { get; private set; }

        public FakeAvailability(params int[] unavailableIds) => _unavailable = unavailableIds.ToHashSet();

        public bool IsAvailable(Provider provider, DateTime requestedStartUtc, DateTime requestedEndUtc)
        {
            Calls++;
            return !_unavailable.Contains(provider.Id);
        }
    }

    // 0.01 degrees of latitude is about 1.1 km.
    public static Provider P(int id, int category = 1, double latOffset = 0.0, double rating = 4.0,
        int reviews = 10, int jobs = 10, int? years = 5, decimal price = 500m, int[]? skills = null)
    {
        var p = new Provider
        {
            Id = id,
            Name = "P" + id,
            Latitude = CustLat + latOffset,
            Longitude = CustLon,
            ServiceRadiusKm = 20,
            RatingAvg = rating,
            ReviewCount = reviews,
            CompletedJobs = jobs,
            ClaimedExperienceYears = years
        };
        p.Services[category] = new ProviderServiceListing(
            id, category, "Service", PricingModel.Fixed, price, new HashSet<int>(skills ?? new[] { 1 }));
        return p;
    }

    public static SearchSnapshot BuildSnapshot(params Provider[] providers)
    {
        var index = new ProviderServiceIndex();
        var grid = new UniformSpatialGrid();
        foreach (var p in providers)
        {
            foreach (var (categoryId, listing) in p.Services)
                index.IndexProvider(p.Id, categoryId, listing.SkillIds);
            grid.Insert(p.Id, p.Latitude, p.Longitude);
        }
        return new SearchSnapshot(index, grid, providers.ToDictionary(p => p.Id));
    }

    // Each provider is built to fail exactly one stage:
    //  1 passes everything   2 wrong skill     3 too far        4 unavailable
    //  5 low rating          6 over budget     7 other category 8 too little experience
    public static (SearchSnapshot Snapshot, FakeAvailability Fake) Scenario() =>
        (BuildSnapshot(P(1), P(2, skills: new[] { 2 }), P(3, latOffset: 0.2), P(4), P(5, rating: 2.0),
                       P(6, price: 2000m), P(7, category: 2), P(8, years: 0)),
         new FakeAvailability(4));

    public static SearchQuery Query(int topK = 10) => new()
    {
        CategoryId = 1,
        RequiredSkillIds = new HashSet<int> { 1 },
        CustomerLatitude = CustLat,
        CustomerLongitude = CustLon,
        SearchRadiusKm = 10,
        TopK = topK
    };

    public static SearchQuery FullQuery()
    {
        var q = Query();
        q.MinRating = 3.0;
        q.MinExperienceYears = 2;
        q.Budget = 1000m;
        q.RequestedStartUtc = Start;
        q.RequestedEndUtc = Start.AddHours(2);
        return q;
    }

    public static string FunnelText(SearchOutcome outcome) =>
        string.Join(",", outcome.Funnel.Select(f => $"{f.Stage}:{f.CandidatesPassed}"));

    public static string IndependentText(SearchOutcome outcome) =>
        string.Join(",", outcome.IndependentCounts.Select(c => $"{c.Constraint}:{c.PassingAlone}"));

    public static List<int> HitIds(SearchOutcome outcome) =>
        outcome.Hits.Select(h => h.Match.ProviderId).ToList();
}