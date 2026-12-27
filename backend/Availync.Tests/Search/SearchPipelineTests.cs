using Availync.Core.Contracts;
using Availync.Core.Models;
using Availync.Engine.Indexing;
using Availync.Engine.Ranking;
using Availync.Engine.Search;
using Availync.Engine.Spatial;
using Xunit;

namespace Availync.Tests.Search;

public class SearchPipelineTests
{
    private const double CustLat = 31.5204, CustLon = 74.3587;
    private static readonly DateTime Start = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private sealed class FakeAvailability : IAvailabilityChecker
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

    private static Provider P(int id, int category = 1, double latOffset = 0.0, double rating = 4.0,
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

    private static SearchSnapshot BuildSnapshot(params Provider[] providers)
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

    private static (SearchSnapshot Snapshot, FakeAvailability Fake) Scenario() =>
        (BuildSnapshot(P(1), P(2, skills: new[] { 2 }), P(3, latOffset: 0.2), P(4), P(5, rating: 2.0),
                       P(6, price: 2000m), P(7, category: 2), P(8, years: 0)),
         new FakeAvailability(4));

    private static SearchQuery Query(int topK = 10) => new()
    {
        CategoryId = 1,
        RequiredSkillIds = new HashSet<int> { 1 },
        CustomerLatitude = CustLat,
        CustomerLongitude = CustLon,
        SearchRadiusKm = 10,
        TopK = topK
    };

    private static SearchQuery FullQuery()
    {
        var q = Query();
        q.MinRating = 3.0;
        q.MinExperienceYears = 2;
        q.Budget = 1000m;
        q.RequestedStartUtc = Start;
        q.RequestedEndUtc = Start.AddHours(2);
        return q;
    }

    private static string FunnelText(SearchOutcome outcome) =>
        string.Join(",", outcome.Funnel.Select(f => $"{f.Stage}:{f.CandidatesPassed}"));

    private static List<int> HitIds(SearchOutcome outcome) =>
        outcome.Hits.Select(h => h.Match.ProviderId).ToList();

    [Fact]
    public void Funnel_records_each_stage_cumulatively_in_order()
    {
        var (snapshot, fake) = Scenario();
        var pipeline = new SearchPipeline(fake, new RankingEngine());

        var outcome = pipeline.Search(snapshot, FullQuery());

        Assert.Equal(
            "Category:7,Skills:6,Location:5,Availability:4,MinRating:3,MinExperience:2,Budget:1",
            FunnelText(outcome));
        Assert.Equal(new List<int> { 1 }, HitIds(outcome));
    }

    [Fact]
    public void Constraints_the_customer_did_not_set_are_left_out_of_the_funnel()
    {
        var (snapshot, fake) = Scenario();
        var query = Query();
        query.RequiredSkillIds = new HashSet<int>();

        var outcome = new SearchPipeline(fake, new RankingEngine()).Search(snapshot, query);

        Assert.Equal("Category:7,Location:6", FunnelText(outcome));
    }

    [Fact]
    public void Plain_search_returns_exact_hits_with_no_relaxed_labels()
    {
        var (snapshot, fake) = Scenario();

        var outcome = new SearchPipeline(fake, new RankingEngine()).Search(snapshot, Query());

        Assert.NotEmpty(outcome.Hits);
        Assert.All(outcome.Hits, h => Assert.False(h.IsRelaxed));
        Assert.Null(outcome.AppliedOverrides);
        Assert.False(outcome.IsRelaxedSearch);
    }

    [Fact]
    public void Invalid_query_returns_errors_and_does_no_work()
    {
        var (snapshot, fake) = Scenario();

        var outcome = new SearchPipeline(fake, new RankingEngine()).Search(snapshot, Query(topK: 0));

        Assert.False(outcome.IsValid);
        Assert.Contains("TopK must be between 1 and 100.", outcome.ValidationErrors);
        Assert.Empty(outcome.Hits);
        Assert.Empty(outcome.Funnel);
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void Filter_order_changes_the_funnel_but_not_the_hits()
    {
        var (snapshot, defaultFake) = Scenario();
        var (_, reorderedFake) = Scenario();

        var defaultOutcome = new SearchPipeline(defaultFake, new RankingEngine())
            .Search(snapshot, FullQuery());

        var reordered = new SearchPipelineOptions
        {
            FilterOrder = new[]
            {
                SearchConstraint.Budget, SearchConstraint.MinExperience,
                SearchConstraint.MinRating, SearchConstraint.Availability
            }
        };
        var reorderedOutcome = new SearchPipeline(reorderedFake, new RankingEngine(), reordered)
            .Search(snapshot, FullQuery());

        Assert.Equal(HitIds(defaultOutcome), HitIds(reorderedOutcome));
        Assert.Equal(
            "Category:7,Skills:6,Location:5,Budget:4,MinExperience:3,MinRating:2,Availability:1",
            FunnelText(reorderedOutcome));
    }

    [Fact]
    public void Availability_is_asked_about_fewer_providers_when_it_runs_later()
    {
        var (snapshot, firstFake) = Scenario();
        var (_, lastFake) = Scenario();

        new SearchPipeline(firstFake, new RankingEngine(),
            new SearchPipelineOptions { ComputeIndependentCounts = false }).Search(snapshot, FullQuery());

        var availabilityLast = new SearchPipelineOptions
        {
            FilterOrder = new[]
            {
                SearchConstraint.Budget, SearchConstraint.MinExperience,
                SearchConstraint.MinRating, SearchConstraint.Availability
            },
            ComputeIndependentCounts = false
        };
        new SearchPipeline(lastFake, new RankingEngine(), availabilityLast).Search(snapshot, FullQuery());

        Assert.Equal(5, firstFake.Calls);
        Assert.Equal(2, lastFake.Calls);
    }
    [Fact]
    public void Availability_is_not_asked_when_no_time_window_is_given()
    {
        var (snapshot, fake) = Scenario();

        new SearchPipeline(fake, new RankingEngine()).Search(snapshot, Query());

        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void Filter_order_must_contain_each_filter_exactly_once()
    {
        var fake = new FakeAvailability();

        Assert.Throws<ArgumentException>(() => new SearchPipeline(fake, new RankingEngine(),
            new SearchPipelineOptions { FilterOrder = new[] { SearchConstraint.Budget } }));

        Assert.Throws<ArgumentException>(() => new SearchPipeline(fake, new RankingEngine(),
            new SearchPipelineOptions
            {
                FilterOrder = new[]
                {
                    SearchConstraint.Budget, SearchConstraint.Budget,
                    SearchConstraint.MinRating, SearchConstraint.Availability
                }
            }));

        Assert.Throws<ArgumentException>(() => new SearchPipeline(fake, new RankingEngine(),
            new SearchPipelineOptions
            {
                FilterOrder = new[]
                {
                    SearchConstraint.Category, SearchConstraint.MinRating,
                    SearchConstraint.MinExperience, SearchConstraint.Budget
                }
            }));
    }

    [Fact]
    public void Provider_known_to_the_index_but_missing_from_the_snapshot_is_skipped()
    {
        var index = new ProviderServiceIndex();
        var grid = new UniformSpatialGrid();
        foreach (var p in new[] { P(1), P(2) })
        {
            index.IndexProvider(p.Id, 1, p.Services[1].SkillIds);
            grid.Insert(p.Id, p.Latitude, p.Longitude);
        }
        var snapshot = new SearchSnapshot(index, grid, new Dictionary<int, Provider> { { 1, P(1) } });

        var outcome = new SearchPipeline(new FakeAvailability(), new RankingEngine()).Search(snapshot, Query());

        Assert.Equal("Category:2,Skills:2,Location:1", FunnelText(outcome));
        Assert.Equal(new List<int> { 1 }, HitIds(outcome));
    }

    [Fact]
    public void Top_k_limits_the_hits_but_not_the_funnel()
    {
        var providers = Enumerable.Range(1, 15).Select(i => P(i, latOffset: i * 0.001)).ToArray();
        var snapshot = BuildSnapshot(providers);

        var outcome = new SearchPipeline(new FakeAvailability(), new RankingEngine())
            .Search(snapshot, Query(topK: 5));

        Assert.Equal(5, outcome.Hits.Count);
        Assert.Equal("Category:15,Skills:15,Location:15", FunnelText(outcome));
    }

    [Fact]
    public void Same_search_twice_gives_the_same_result()
    {
        var (snapshot, fake) = Scenario();
        var pipeline = new SearchPipeline(fake, new RankingEngine());

        var first = pipeline.Search(snapshot, Query());
        var second = pipeline.Search(snapshot, Query());

        Assert.Equal(HitIds(first), HitIds(second));
        Assert.Equal(FunnelText(first), FunnelText(second));
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        var (snapshot, fake) = Scenario();
        var pipeline = new SearchPipeline(fake, new RankingEngine());

        Assert.Throws<ArgumentNullException>(() => pipeline.Search(null!, Query()));
        Assert.Throws<ArgumentNullException>(() => pipeline.Search(snapshot, null!));
        Assert.Throws<ArgumentNullException>(() => new SearchPipeline(null!, new RankingEngine()));
        Assert.Throws<ArgumentNullException>(() => new SearchPipeline(fake, null!));
    }

    [Fact]
    public void MinRating_UsesRawRating_ExcludesUnratedProviderWithHigherBayesianPrior()
    {
        var unrated = P(1, rating: 0.0, reviews: 0, jobs: 0);
        var rated = P(2, rating: 4.6, reviews: 10, jobs: 10);
        var snapshot = BuildSnapshot(unrated, rated);
        var pipeline = new SearchPipeline(new FakeAvailability(), new RankingEngine());

        var query = Query();
        query.MinRating = 3.5;

        var outcome = pipeline.Search(snapshot, query);

        Assert.Equal(new[] { 2 }, HitIds(outcome));
    }

    [Fact]
    public void AvailabilityTolerance_RanksExactMatchesStrictlyAheadOfHigherRatedNearMiss()
    {
        // Monday 09:00-17:00 PKT = 04:00-12:00 UTC
        var exact = P(1, rating: 3.5, reviews: 5, jobs: 2);
        exact.WeeklyRules.Add(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));

        var nearMiss = P(2, rating: 5.0, reviews: 50, jobs: 50);
        nearMiss.WeeklyRules.Add(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        // Booked 05:00-05:30 UTC -> available 30 min after 05:00-06:00 request
        nearMiss.BookedJobs.Add(new TimeInterval(
            new DateTime(2026, 1, 5, 5, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 1, 5, 5, 30, 0, DateTimeKind.Utc)));

        var snapshot = BuildSnapshot(exact, nearMiss);
        var pipeline = new SearchPipeline(new Availync.Engine.Availability.AvailabilityChecker(), new RankingEngine());

        var queryZeroTol = Query();
        queryZeroTol.RequestedStartUtc = new DateTime(2026, 1, 5, 5, 0, 0, DateTimeKind.Utc);
        queryZeroTol.RequestedEndUtc = new DateTime(2026, 1, 5, 6, 0, 0, DateTimeKind.Utc);
        queryZeroTol.AvailabilityToleranceMinutes = 0;

        var strictOutcome = pipeline.Search(snapshot, queryZeroTol);
        Assert.Equal(new[] { 1 }, HitIds(strictOutcome));

        var queryWithTol = Query();
        queryWithTol.RequestedStartUtc = new DateTime(2026, 1, 5, 5, 0, 0, DateTimeKind.Utc);
        queryWithTol.RequestedEndUtc = new DateTime(2026, 1, 5, 6, 0, 0, DateTimeKind.Utc);
        queryWithTol.AvailabilityToleranceMinutes = 60;

        var tolOutcome = pipeline.Search(snapshot, queryWithTol);
        Assert.Equal(new[] { 1, 2 }, HitIds(tolOutcome)); // exact ALWAYS first
        Assert.False(tolOutcome.Hits[0].IsNearMissAvailability);
        Assert.True(tolOutcome.Hits[1].IsNearMissAvailability);
        Assert.Equal(30, tolOutcome.Hits[1].AvailabilityOffsetMinutes);
        Assert.Equal("Available 30 min after requested time", tolOutcome.Hits[1].AvailabilityNote);
    }
}
