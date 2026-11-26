using Availync.Engine.Indexing;
using Availync.Engine.Ranking;
using Availync.Engine.Search;
using Xunit;
using static Availync.Tests.Search.SearchTestKit;

namespace Availync.Tests.Search;

public sealed class SearchPipelineHardeningTests
{
    [Fact]
    public void Provider_outside_own_service_radius_is_excluded_inside_customer_radius()
    {
        // 0.045 degrees of latitude is approximately 5 km.
        var provider = P(1, latOffset: 0.045);
        provider.ServiceRadiusKm = 3;

        var pipeline = new SearchPipeline(new FakeAvailability(), new RankingEngine());
        var outcome = pipeline.Search(BuildSnapshot(provider), Query());

        Assert.True(outcome.IsValid);
        Assert.Empty(outcome.Hits);
        Assert.Equal(0, outcome.Funnel.Single(
            stage => stage.Stage == nameof(SearchConstraint.Location)).CandidatesPassed);
    }

    [Fact]
    public void Equal_radius_override_is_not_a_relaxation()
    {
        var query = Query();
        var pipeline = new SearchPipeline(new FakeAvailability(), new RankingEngine());

        var outcome = pipeline.SearchRelaxed(
            BuildSnapshot(P(1)), query,
            new SearchOverrides(SearchRadiusKm: query.SearchRadiusKm));

        Assert.False(outcome.IsValid);
        Assert.Contains(outcome.ValidationErrors,
            error => error.Contains("SearchRadiusKm", StringComparison.Ordinal));
    }

    [Fact]
    public void Equal_rating_override_is_not_a_relaxation()
    {
        var query = Query();
        query.MinRating = 4.0;
        var pipeline = new SearchPipeline(new FakeAvailability(), new RankingEngine());

        var outcome = pipeline.SearchRelaxed(
            BuildSnapshot(P(1)), query,
            new SearchOverrides(MinRating: query.MinRating));

        Assert.False(outcome.IsValid);
        Assert.Contains(outcome.ValidationErrors,
            error => error.Contains("MinRating", StringComparison.Ordinal));
    }

    [Fact]
    public void Equal_budget_override_is_not_a_relaxation()
    {
        var query = Query();
        query.Budget = 1000m;
        var pipeline = new SearchPipeline(new FakeAvailability(), new RankingEngine());

        var outcome = pipeline.SearchRelaxed(
            BuildSnapshot(P(1)), query,
            new SearchOverrides(Budget: query.Budget));

        Assert.False(outcome.IsValid);
        Assert.Contains(outcome.ValidationErrors,
            error => error.Contains("Budget", StringComparison.Ordinal));
    }

    [Fact]
    public void Search_time_window_rejects_unspecified_datetime_kind()
    {
        var query = Query();
        query.RequestedStartUtc = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Unspecified);
        query.RequestedEndUtc = new DateTime(2026, 12, 1, 11, 0, 0, DateTimeKind.Unspecified);

        var errors = SearchQueryValidator.Validate(query);

        Assert.Contains(errors,
            error => error.Contains("DateTimeKind.Utc", StringComparison.Ordinal));
    }

    [Fact]
    public void Ranking_weights_reject_nan()
    {
        var weights = new RankingWeights { Skill = double.NaN };
        Assert.Throws<ArgumentException>(() => weights.Validate());
    }

    [Fact]
    public void Ranking_weights_reject_infinity()
    {
        var weights = new RankingWeights { Skill = double.PositiveInfinity };
        Assert.Throws<ArgumentException>(() => weights.Validate());
    }

    [Fact]
    public void Budget_scores_must_be_between_zero_and_one()
    {
        var weights = new RankingWeights { WithinBudgetScore = 1.1 };
        Assert.Throws<ArgumentException>(() => weights.Validate());
    }

    [Fact]
    public void Default_filter_order_is_not_backed_by_a_mutable_array()
    {
        Assert.IsNotType<SearchConstraint[]>(SearchPipelineOptions.DefaultFilterOrder);
    }
}
