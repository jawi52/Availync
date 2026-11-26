using Availync.Core.Models;
using Availync.Engine.Ranking;
using Availync.Engine.Search;
using Xunit;
using static Availync.Tests.Search.SearchTestKit;

namespace Availync.Tests.Search;

public class RelaxationTests
{
    private static SearchOutcome Run(SearchSnapshot snapshot, SearchQuery query,
        SearchPipelineOptions? options = null, FakeAvailability? fake = null) =>
        new SearchPipeline(fake ?? new FakeAvailability(), new RankingEngine(), options).Search(snapshot, query);

    private static string QueryText(SearchQuery q) => string.Join("|",
        q.CategoryId, string.Join(",", q.RequiredSkillIds.OrderBy(x => x)),
        q.CustomerLatitude, q.CustomerLongitude, q.SearchRadiusKm,
        q.RequestedStartUtc?.ToString("o"), q.RequestedEndUtc?.ToString("o"),
        q.Budget, q.MinRating, q.MinExperienceYears, q.TopK);

    [Fact]
    public void Radius_suggestion_is_the_smallest_step_that_adds_a_provider()
    {
        // 0.07 degrees is about 7.8 km and 0.1 degrees is about 11.1 km from the customer.
        var snapshot = BuildSnapshot(P(1, latOffset: 0.07), P(2, latOffset: 0.1));
        var query = Query();
        query.SearchRadiusKm = 5;

        var outcome = Run(snapshot, query);

        var suggestion = Assert.Single(outcome.Suggestions);
        Assert.Equal(RelaxationKind.Radius, suggestion.Kind);
        Assert.Equal(9, suggestion.Overrides!.SearchRadiusKm);   // 7 km is too small, 9 km reaches provider 1
        Assert.Equal(1, suggestion.ProviderCount);
        Assert.Equal("Increase the search radius from 5 km to 9 km: 1 provider.", suggestion.Description);
    }

    [Fact]
    public void Rating_suggestion_lowers_the_minimum_one_step_at_a_time()
    {
        var snapshot = BuildSnapshot(P(1, rating: 3.0), P(2, rating: 3.4), P(3, rating: 3.2));
        var query = Query();
        query.MinRating = 4.0;

        var outcome = Run(snapshot, query);

        var suggestion = Assert.Single(outcome.Suggestions);
        Assert.Equal(RelaxationKind.MinRating, suggestion.Kind);
        Assert.Equal(3.4, suggestion.Overrides!.MinRating);
        Assert.Equal(1, suggestion.ProviderCount);
        Assert.Equal("Lower the minimum rating from 4.0 to 3.4: 1 provider.", suggestion.Description);
    }

    [Fact]
    public void Budget_suggestion_raises_the_budget_ten_percent_at_a_time()
    {
        var snapshot = BuildSnapshot(P(1, price: 1500m), P(2, price: 1800m));
        var query = Query();
        query.Budget = 1000m;

        var outcome = Run(snapshot, query);

        var suggestion = Assert.Single(outcome.Suggestions);
        Assert.Equal(RelaxationKind.Budget, suggestion.Kind);
        Assert.Equal(1500m, suggestion.Overrides!.Budget);        // +50% is the first step that reaches 1500
        Assert.Equal(1, suggestion.ProviderCount);
        Assert.Equal("Increase the budget from PKR 1,000 to PKR 1,500 (+50%): 1 provider.", suggestion.Description);
    }

    [Fact]
    public void Only_requirements_the_customer_set_are_suggested()
    {
        // No rating, budget or time window in the query, so only the radius can be relaxed.
        var snapshot = BuildSnapshot(P(1, latOffset: 0.1));
        var query = Query();
        query.SearchRadiusKm = 5;

        var outcome = Run(snapshot, query);

        Assert.Equal(new[] { RelaxationKind.Radius }, outcome.Suggestions.Select(s => s.Kind));
        Assert.Equal(13, outcome.Suggestions[0].Overrides!.SearchRadiusKm);
    }

    [Fact]
    public void Time_window_is_advice_only_with_nothing_to_apply()
    {
        var snapshot = BuildSnapshot(P(1), P(2));
        var query = Query();
        query.RequestedStartUtc = Start;
        query.RequestedEndUtc = Start.AddHours(2);

        var outcome = Run(snapshot, query, fake: new FakeAvailability(1, 2)); // both providers are busy

        var suggestion = Assert.Single(outcome.Suggestions);
        Assert.Equal(RelaxationKind.TimeWindow, suggestion.Kind);
        Assert.False(suggestion.IsApplicable);
        Assert.Null(suggestion.Overrides);
        Assert.Equal(2, suggestion.ProviderCount);
    }

    [Fact]
    public void Original_query_is_never_changed()
    {
        var snapshot = BuildSnapshot(P(1, latOffset: 0.1, rating: 3.0, price: 1500m));
        var query = Query();
        query.SearchRadiusKm = 5;
        query.MinRating = 4.0;
        query.Budget = 1000m;
        query.RequestedStartUtc = Start;
        query.RequestedEndUtc = Start.AddHours(2);
        string before = QueryText(query);

        var outcome = Run(snapshot, query, fake: new FakeAvailability(1));

        Assert.Equal(before, QueryText(query));
        Assert.NotNull(outcome.Diagnosis); // the search really did run and fail
    }

    [Fact]
    public void No_suggestion_when_no_step_within_the_cap_helps()
    {
        var snapshot = BuildSnapshot(P(1, latOffset: 1.0)); // about 111 km away, beyond the 30 km cap
        var query = Query();
        query.SearchRadiusKm = 5;

        var outcome = Run(snapshot, query);

        Assert.Empty(outcome.Hits);
        Assert.Empty(outcome.Suggestions);
        Assert.NotNull(outcome.Diagnosis);
    }

    [Fact]
    public void No_suggestions_when_the_search_already_has_results()
    {
        var (snapshot, fake) = Scenario();

        var outcome = Run(snapshot, Query(), fake: fake);

        Assert.NotEmpty(outcome.Hits);
        Assert.Empty(outcome.Suggestions);
    }

    [Fact]
    public void Few_results_can_also_get_suggestions_when_the_threshold_allows_it()
    {
        var snapshot = BuildSnapshot(P(1, price: 500m), P(2, price: 1200m));
        var query = Query();
        query.Budget = 1000m;

        var outcome = Run(snapshot, query, new SearchPipelineOptions { SuggestRelaxationsWhenHitsAtMost = 1 });

        Assert.Single(outcome.Hits); // provider 2 is over budget
        var suggestion = Assert.Single(outcome.Suggestions);
        Assert.Equal(RelaxationKind.Budget, suggestion.Kind);
        Assert.Equal(1200m, suggestion.Overrides!.Budget);   // +10% still gives 1, +20% adds provider 2
        Assert.Equal(2, suggestion.ProviderCount);
    }

    [Fact]
    public void Suggestions_can_be_switched_off()
    {
        var snapshot = BuildSnapshot(P(1, latOffset: 0.1));
        var query = Query();
        query.SearchRadiusKm = 5;

        var outcome = Run(snapshot, query, new SearchPipelineOptions { SuggestRelaxationsWhenHitsAtMost = -1 });

        Assert.Empty(outcome.Hits);
        Assert.Empty(outcome.Suggestions);
    }

    [Fact]
    public void Finder_stops_at_the_first_step_that_helps()
    {
        var calledWithRadius = new List<double>();
        var finder = new RelaxationFinder((_, q) =>
        {
            calledWithRadius.Add(q.SearchRadiusKm);
            return q.SearchRadiusKm >= 12 ? 5 : 0; // a fake counter: 12 km or more finds 5 providers
        });
        var query = Query();
        query.SearchRadiusKm = 8;

        var suggestions = finder.Suggest(BuildSnapshot(), query);

        var suggestion = Assert.Single(suggestions);
        Assert.Equal(12, suggestion.Overrides!.SearchRadiusKm);
        Assert.Equal(5, suggestion.ProviderCount);
        Assert.Equal(new[] { 8.0, 10.0, 12.0 }, calledWithRadius); // the original, then two steps, then it stops
    }

    [Fact]
    public void Relaxation_options_reject_unsafe_values()
    {
        Assert.Throws<ArgumentException>(() => new RelaxationOptions { RadiusStepKm = 0 }.Validate());
        Assert.Throws<ArgumentException>(() => new RelaxationOptions { MaxRadiusKm = 500 }.Validate());
        Assert.Throws<ArgumentException>(() => new RelaxationOptions { RatingStep = 0 }.Validate());
        Assert.Throws<ArgumentException>(() => new RelaxationOptions { MinRatingFloor = 9 }.Validate());
        Assert.Throws<ArgumentException>(() => new RelaxationOptions { BudgetStepFraction = 0m }.Validate());
        Assert.Throws<ArgumentException>(() => new RelaxationOptions { MaxBudgetIncreaseFraction = 0m }.Validate());
        Assert.Throws<ArgumentException>(() => new SearchPipeline(new FakeAvailability(), new RankingEngine(),
            new SearchPipelineOptions { SuggestRelaxationsWhenHitsAtMost = -2 }));
    }

    [Fact]
    public void Copy_without_overrides_has_every_value_and_its_own_skill_set()
    {
        var original = FullQuery();
        original.RequiredSkillIds = new HashSet<int> { 1, 2, 3 };

        var copy = QueryOverrides.Apply(original, null);

        // Reflection: if a property is ever added to SearchQuery and forgotten in the copy, this fails.
        foreach (var property in typeof(SearchQuery).GetProperties())
        {
            var a = property.GetValue(original);
            var b = property.GetValue(copy);
            if (a is HashSet<int> skillsA)
            {
                Assert.NotSame(a, b);
                Assert.True(skillsA.SetEquals((HashSet<int>)b!));
            }
            else
            {
                Assert.Equal(a, b);
            }
        }
    }

    [Fact]
    public void Overrides_change_only_the_copy_and_only_the_chosen_fields()
    {
        var original = FullQuery();
        string before = QueryText(original);

        var copy = QueryOverrides.Apply(original, new SearchOverrides(SearchRadiusKm: 12, MinRating: 2.5, Budget: 1500m));

        Assert.Equal(12, copy.SearchRadiusKm);
        Assert.Equal(2.5, copy.MinRating);
        Assert.Equal(1500m, copy.Budget);
        Assert.Equal(original.MinExperienceYears, copy.MinExperienceYears);
        Assert.Equal(original.RequestedStartUtc, copy.RequestedStartUtc);
        Assert.Equal(before, QueryText(original)); // the original is untouched

        var partial = QueryOverrides.Apply(original, new SearchOverrides(Budget: 2000m));
        Assert.Equal(original.SearchRadiusKm, partial.SearchRadiusKm);
        Assert.Equal(original.MinRating, partial.MinRating);
    }

    [Fact]
    public void Copy_without_time_window_removes_only_the_time()
    {
        var original = FullQuery();

        var copy = QueryOverrides.WithoutTimeWindow(original);

        Assert.Null(copy.RequestedStartUtc);
        Assert.Null(copy.RequestedEndUtc);
        Assert.Equal(original.Budget, copy.Budget);
        Assert.NotNull(original.RequestedStartUtc); // the original keeps its time window
    }
}