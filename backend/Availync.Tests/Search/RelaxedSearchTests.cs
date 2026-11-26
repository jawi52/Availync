using Availync.Core.Models;
using Availync.Engine.Ranking;
using Availync.Engine.Search;
using Xunit;
using static Availync.Tests.Search.SearchTestKit;

namespace Availync.Tests.Search;

public class RelaxedSearchTests
{
    private static SearchPipeline Pipeline() => new(new FakeAvailability(), new RankingEngine());

    private static string QueryText(SearchQuery q) => string.Join("|",
        q.CategoryId, string.Join(",", q.RequiredSkillIds.OrderBy(x => x)),
        q.CustomerLatitude, q.CustomerLongitude, q.SearchRadiusKm,
        q.RequestedStartUtc?.ToString("o"), q.RequestedEndUtc?.ToString("o"),
        q.Budget, q.MinRating, q.MinExperienceYears, q.TopK);

    [Fact]
    public void Only_results_that_needed_the_radius_relaxation_are_labelled()
    {
        // About 3.3 km and 7.8 km from the customer.
        var snapshot = BuildSnapshot(P(1, latOffset: 0.03), P(2, latOffset: 0.07));
        var query = Query();
        query.SearchRadiusKm = 5;
        var accepted = new SearchOverrides(SearchRadiusKm: 9);

        var outcome = Pipeline().SearchRelaxed(snapshot, query, accepted);

        Assert.True(outcome.IsValid);
        Assert.True(outcome.IsRelaxedSearch);
        Assert.Equal(accepted, outcome.AppliedOverrides);
        Assert.Equal("Category:2,Skills:2,Location:2", FunnelText(outcome));

        var near = outcome.Hits.Single(h => h.Match.ProviderId == 1);
        var far = outcome.Hits.Single(h => h.Match.ProviderId == 2);

        Assert.False(near.IsRelaxed); // it would have matched the original query too
        Assert.True(far.IsRelaxed);
        Assert.Equal(new[] { "Radius relaxed: 7.8 km away, your original radius was 5 km." },
            far.RelaxedRequirements);
        Assert.Equal(far.RelaxedRequirements[0], far.Match.ScoreExplanations[0]);
        Assert.DoesNotContain(near.Match.ScoreExplanations, t => t.Contains("relaxed"));
    }

    [Fact]
    public void Minimum_rating_relaxation_labels_only_the_provider_below_the_original_minimum()
    {
        var snapshot = BuildSnapshot(P(1, rating: 4.5), P(2, rating: 3.4));
        var query = Query();
        query.MinRating = 4.0;

        var outcome = Pipeline().SearchRelaxed(snapshot, query, new SearchOverrides(MinRating: 3.0));

        Assert.Equal(2, outcome.Hits.Count);
        Assert.False(outcome.Hits.Single(h => h.Match.ProviderId == 1).IsRelaxed);
        Assert.Equal(new[] { "Minimum rating relaxed: rated 3.4, your original minimum was 4.0." },
            outcome.Hits.Single(h => h.Match.ProviderId == 2).RelaxedRequirements);
    }

    [Fact]
    public void Budget_relaxation_labels_only_the_provider_above_the_original_budget()
    {
        var snapshot = BuildSnapshot(P(1, price: 800m), P(2, price: 1500m));
        var query = Query();
        query.Budget = 1000m;

        var outcome = Pipeline().SearchRelaxed(snapshot, query, new SearchOverrides(Budget: 1500m));

        Assert.Equal("Category:2,Skills:2,Location:2,Budget:2", FunnelText(outcome));
        Assert.False(outcome.Hits.Single(h => h.Match.ProviderId == 1).IsRelaxed);
        Assert.Equal(new[] { "Budget relaxed: priced at PKR 1,500, your original budget was PKR 1,000." },
            outcome.Hits.Single(h => h.Match.ProviderId == 2).RelaxedRequirements);
    }

    [Fact]
    public void A_result_that_needed_two_relaxations_gets_both_labels()
    {
        var snapshot = BuildSnapshot(P(1), P(2, latOffset: 0.07, price: 1500m));
        var query = Query();
        query.SearchRadiusKm = 5;
        query.Budget = 1000m;

        var outcome = Pipeline().SearchRelaxed(snapshot, query,
            new SearchOverrides(SearchRadiusKm: 9, Budget: 1500m));

        var hit = outcome.Hits.Single(h => h.Match.ProviderId == 2);
        Assert.Equal(2, hit.RelaxedRequirements.Count);
        Assert.StartsWith("Radius relaxed", hit.RelaxedRequirements[0]);
        Assert.StartsWith("Budget relaxed", hit.RelaxedRequirements[1]);
        Assert.False(outcome.Hits.Single(h => h.Match.ProviderId == 1).IsRelaxed);
    }

    [Fact]
    public void Accepting_a_radius_suggestion_gives_exactly_the_promised_providers()
    {
        var snapshot = BuildSnapshot(P(1, latOffset: 0.1)); // about 11.1 km away
        var query = Query();
        query.SearchRadiusKm = 5;
        var pipeline = Pipeline();

        var exact = pipeline.Search(snapshot, query);
        var suggestion = Assert.Single(exact.Suggestions);
        var relaxed = pipeline.SearchRelaxed(snapshot, query, suggestion.Overrides!);

        Assert.Empty(exact.Hits);
        Assert.Equal(suggestion.ProviderCount, relaxed.Hits.Count);
        Assert.All(relaxed.Hits, h => Assert.True(h.IsRelaxed));
    }

    [Fact]
    public void Accepting_a_budget_suggestion_gives_exactly_the_promised_providers()
    {
        var snapshot = BuildSnapshot(P(1, price: 1500m), P(2, price: 1800m));
        var query = Query();
        query.Budget = 1000m;
        var pipeline = Pipeline();

        var suggestion = Assert.Single(pipeline.Search(snapshot, query).Suggestions);
        var relaxed = pipeline.SearchRelaxed(snapshot, query, suggestion.Overrides!);

        Assert.Equal(suggestion.ProviderCount, relaxed.Hits.Count);
        Assert.All(relaxed.Hits, h => Assert.True(h.IsRelaxed));
    }

    [Fact]
    public void Overrides_that_do_not_loosen_anything_are_rejected()
    {
        var snapshot = BuildSnapshot(P(1));
        var withEverything = Query();
        withEverything.SearchRadiusKm = 5;
        withEverything.MinRating = 4.0;
        withEverything.Budget = 1000m;
        var pipeline = Pipeline();

        Assert.Contains("At least one relaxation must be supplied.",
            pipeline.SearchRelaxed(snapshot, withEverything, new SearchOverrides()).ValidationErrors);

        Assert.Contains("SearchRadiusKm can only be increased when relaxing a search.",
            pipeline.SearchRelaxed(snapshot, withEverything, new SearchOverrides(SearchRadiusKm: 4)).ValidationErrors);

        Assert.Contains("MinRating can only be lowered when relaxing a search.",
            pipeline.SearchRelaxed(snapshot, withEverything, new SearchOverrides(MinRating: 4.5)).ValidationErrors);

        Assert.Contains("Budget can only be increased when relaxing a search.",
            pipeline.SearchRelaxed(snapshot, withEverything, new SearchOverrides(Budget: 900m)).ValidationErrors);

        // The original search set no rating and no budget, so there is nothing to relax.
        var plain = Query();
        Assert.Contains("MinRating cannot be relaxed because the original search had no minimum rating.",
            pipeline.SearchRelaxed(snapshot, plain, new SearchOverrides(MinRating: 3.0)).ValidationErrors);
        Assert.Contains("Budget cannot be relaxed because the original search had no budget.",
            pipeline.SearchRelaxed(snapshot, plain, new SearchOverrides(Budget: 2000m)).ValidationErrors);

        // A rejected request does no search at all.
        var rejected = pipeline.SearchRelaxed(snapshot, withEverything, new SearchOverrides(SearchRadiusKm: 4));
        Assert.Empty(rejected.Hits);
        Assert.Empty(rejected.Funnel);
    }

    [Fact]
    public void An_invalid_original_query_is_rejected_before_the_overrides_are_looked_at()
    {
        var outcome = Pipeline().SearchRelaxed(BuildSnapshot(P(1)), Query(topK: 0), new SearchOverrides(SearchRadiusKm: 9));

        Assert.Contains("TopK must be between 1 and 100.", outcome.ValidationErrors);
        Assert.Empty(outcome.Hits);
    }

    [Fact]
    public void Relaxed_values_must_still_respect_the_normal_limits()
    {
        var outcome = Pipeline().SearchRelaxed(BuildSnapshot(P(1)), Query(), new SearchOverrides(SearchRadiusKm: 500));

        Assert.Contains("SearchRadiusKm must be greater than 0 and no more than 200.", outcome.ValidationErrors);
        Assert.Empty(outcome.Hits);
    }

    [Fact]
    public void The_original_query_is_never_changed()
    {
        var snapshot = BuildSnapshot(P(1, latOffset: 0.07, rating: 3.4, price: 1500m));
        var query = FullQuery();
        query.SearchRadiusKm = 5;
        string before = QueryText(query);

        Pipeline().SearchRelaxed(snapshot, query,
            new SearchOverrides(SearchRadiusKm: 9, MinRating: 3.0, Budget: 1500m));

        Assert.Equal(before, QueryText(query));
    }

    [Fact]
    public void A_relaxed_search_that_still_finds_nothing_is_diagnosed_and_gets_no_suggestions()
    {
        var snapshot = BuildSnapshot(P(1, latOffset: 1.0)); // about 111 km away
        var query = Query();
        query.SearchRadiusKm = 5;

        var outcome = Pipeline().SearchRelaxed(snapshot, query, new SearchOverrides(SearchRadiusKm: 9));

        Assert.Empty(outcome.Hits);
        Assert.NotNull(outcome.Diagnosis);
        Assert.Equal(new[] { SearchConstraint.Location }, outcome.Diagnosis!.LimitingConstraints);
        Assert.Empty(outcome.Suggestions);
        Assert.True(outcome.IsRelaxedSearch);
    }

    [Fact]
    public void Labels_reach_callers_that_only_know_the_core_response()
    {
        var snapshot = BuildSnapshot(P(1, latOffset: 0.07));
        var query = Query();
        query.SearchRadiusKm = 5;

        var outcome = Pipeline().SearchRelaxed(snapshot, query, new SearchOverrides(SearchRadiusKm: 9));
        var response = outcome.ToSearchResponse();

        Assert.Equal("Radius relaxed: 7.8 km away, your original radius was 5 km.",
            response.Results[0].ScoreExplanations[0]);
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        var snapshot = BuildSnapshot(P(1));
        var pipeline = Pipeline();
        var overrides = new SearchOverrides(SearchRadiusKm: 9);

        Assert.Throws<ArgumentNullException>(() => pipeline.SearchRelaxed(null!, Query(), overrides));
        Assert.Throws<ArgumentNullException>(() => pipeline.SearchRelaxed(snapshot, null!, overrides));
        Assert.Throws<ArgumentNullException>(() => pipeline.SearchRelaxed(snapshot, Query(), null!));
    }
}