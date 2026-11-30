using Availync.Core.Models;
using Availync.Engine.Search;
using Xunit;

namespace Availync.Tests.Search;

public class SearchModelsTests
{
    private static SearchHit Hit(int id, params string[] relaxed) =>
        new(new ProviderMatch { ProviderId = id, RankingScore = 0.5 }, relaxed);

    [Fact]
    public void Default_outcome_is_valid_exact_and_empty()
    {
        var outcome = new SearchOutcome();
        Assert.True(outcome.IsValid);
        Assert.False(outcome.IsRelaxedSearch);
        Assert.Empty(outcome.Hits);
        Assert.Empty(outcome.Suggestions);
        Assert.Null(outcome.Diagnosis);
    }

    [Fact]
    public void Overrides_with_no_values_are_empty_and_any_value_makes_them_non_empty()
    {
        Assert.True(new SearchOverrides().IsEmpty);
        Assert.False(new SearchOverrides(SearchRadiusKm: 12).IsEmpty);
        Assert.False(new SearchOverrides(MinRating: 3.5).IsEmpty);
        Assert.False(new SearchOverrides(Budget: 1500m).IsEmpty);
    }

    [Fact]
    public void Relaxed_search_flag_needs_non_empty_overrides()
    {
        Assert.False(new SearchOutcome { AppliedOverrides = new SearchOverrides() }.IsRelaxedSearch);
        Assert.True(new SearchOutcome { AppliedOverrides = new SearchOverrides(SearchRadiusKm: 12) }.IsRelaxedSearch);
    }

    [Fact]
    public void Hit_is_relaxed_only_when_it_lists_a_relaxed_requirement()
    {
        Assert.False(Hit(1).IsRelaxed);
        Assert.True(Hit(2, "Radius relaxed from 8 km to 10 km").IsRelaxed);
    }

    [Fact]
    public void Time_window_suggestion_is_advice_only()
    {
        var advice = new RelaxationSuggestion(RelaxationKind.TimeWindow, "Try another time", 3, null);
        var applicable = new RelaxationSuggestion(RelaxationKind.Radius, "Increase radius", 4,
            new SearchOverrides(SearchRadiusKm: 10));

        Assert.False(advice.IsApplicable);
        Assert.True(applicable.IsApplicable);
    }

    [Fact]
    public void ToSearchResponse_carries_results_funnel_and_diagnosis()
    {
        var outcome = new SearchOutcome
        {
            Hits = new[] { Hit(7), Hit(3) },
            Funnel = new[] { new StageCount("Category", 10), new StageCount("Skills", 4) },
            Diagnosis = new SearchDiagnosis(new[] { SearchConstraint.Budget }, "Everything fails on budget.")
        };

        var response = outcome.ToSearchResponse();

        Assert.Equal(new[] { 7, 3 }, response.Results.Select(r => r.ProviderId));
        Assert.Equal(2, response.StageCounts.Count);
        Assert.Equal("Skills", response.StageCounts[1].Stage);
        Assert.Equal(new[] { "Everything fails on budget." }, response.FailureDiagnoses);
    }

    [Fact]
    public void ToSearchResponse_lists_validation_errors_before_the_diagnosis()
    {
        var outcome = new SearchOutcome
        {
            ValidationErrors = new[] { "TopK must be between 1 and 100." },
            Diagnosis = new SearchDiagnosis(Array.Empty<SearchConstraint>(), "No match.")
        };

        Assert.False(outcome.IsValid);
        Assert.Equal(new[] { "TopK must be between 1 and 100.", "No match." },
            outcome.ToSearchResponse().FailureDiagnoses);
    }
}
