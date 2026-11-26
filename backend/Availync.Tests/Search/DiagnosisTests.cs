using Availync.Core.Models;
using Availync.Engine.Ranking;
using Availync.Engine.Search;
using Xunit;
using static Availync.Tests.Search.SearchTestKit;

namespace Availync.Tests.Search;

public class DiagnosisTests
{
    private static SearchOutcome Run(SearchSnapshot snapshot, SearchQuery query,
        SearchPipelineOptions? options = null) =>
        new SearchPipeline(new FakeAvailability(), new RankingEngine(), options).Search(snapshot, query);

    [Fact]
    public void Empty_category_is_diagnosed_as_a_category_problem()
    {
        var snapshot = BuildSnapshot(P(1, category: 2)); // nobody offers category 1

        var outcome = Run(snapshot, Query());

        Assert.Empty(outcome.Hits);
        Assert.Equal(new[] { SearchConstraint.Category }, outcome.Diagnosis!.LimitingConstraints);
        Assert.Equal("No provider is currently listed in this category.", outcome.Diagnosis.Explanation);
    }

    [Fact]
    public void Everything_failing_only_on_budget_names_the_budget()
    {
        var snapshot = BuildSnapshot(P(1, price: 2000m), P(2, price: 2000m), P(3, price: 2000m));
        var query = Query();
        query.Budget = 1000m;

        var outcome = Run(snapshot, query);

        Assert.Empty(outcome.Hits);
        Assert.Equal(new[] { SearchConstraint.Budget }, outcome.Diagnosis!.LimitingConstraints);
        Assert.Equal("3 providers offer this category, but none fits your budget of PKR 1,000.",
            outcome.Diagnosis.Explanation);
    }

    [Fact]
    public void A_single_provider_uses_the_singular_form()
    {
        var snapshot = BuildSnapshot(P(1, price: 2000m));
        var query = Query();
        query.Budget = 1000m;

        var outcome = Run(snapshot, query);

        Assert.Equal("1 provider offers this category, but none fits your budget of PKR 1,000.",
            outcome.Diagnosis!.Explanation);
    }

    [Fact]
    public void Skills_nobody_offers_are_named_as_the_limiting_constraint()
    {
        var snapshot = BuildSnapshot(P(1, skills: new[] { 2 }), P(2, skills: new[] { 2 }));

        var outcome = Run(snapshot, Query()); // the query asks for skill 1

        Assert.Equal(new[] { SearchConstraint.Skills }, outcome.Diagnosis!.LimitingConstraints);
        Assert.Equal("2 providers offer this category, but none offers all 1 skill(s) you asked for.",
            outcome.Diagnosis.Explanation);
    }

    [Fact]
    public void Two_requirements_that_each_remove_everyone_are_both_named()
    {
        var snapshot = BuildSnapshot(
            P(1, latOffset: 0.5, price: 2000m), P(2, latOffset: 0.5, price: 2000m), P(3, latOffset: 0.5, price: 2000m));
        var query = Query();
        query.Budget = 1000m;

        var outcome = Run(snapshot, query);

        Assert.Equal(new[] { SearchConstraint.Location, SearchConstraint.Budget },
            outcome.Diagnosis!.LimitingConstraints);
        Assert.Equal(
            "3 providers offer this category, but none is within 10 km of you and inside their own service area, and none fits your budget of PKR 1,000.",
            outcome.Diagnosis.Explanation);
    }

    [Fact]
    public void When_only_the_combination_fails_the_strictest_requirements_are_named()
    {
        // Provider 1 fails only budget, 2 fails only rating, 3 fails only experience.
        var snapshot = BuildSnapshot(P(1, price: 2000m), P(2, rating: 2.0), P(3, years: 0));
        var query = Query();
        query.MinRating = 3.0;
        query.MinExperienceYears = 2;
        query.Budget = 1000m;

        var outcome = Run(snapshot, query);

        Assert.Empty(outcome.Hits);
        Assert.Equal(
            new[] { SearchConstraint.MinRating, SearchConstraint.MinExperience, SearchConstraint.Budget },
            outcome.Diagnosis!.LimitingConstraints);
        Assert.Contains("no provider meets all of them together", outcome.Diagnosis.Explanation);
        Assert.Contains("your minimum rating, your minimum experience and your budget", outcome.Diagnosis.Explanation);
        Assert.Contains("met by 2 of 3", outcome.Diagnosis.Explanation);
    }

    [Fact]
    public void Without_independent_counts_the_first_empty_stage_is_reported_with_a_caveat()
    {
        var snapshot = BuildSnapshot(P(1, price: 2000m), P(2, price: 2000m), P(3, price: 2000m));
        var query = Query();
        query.Budget = 1000m;

        var outcome = Run(snapshot, query, new SearchPipelineOptions { ComputeIndependentCounts = false });

        Assert.Equal(new[] { SearchConstraint.Budget }, outcome.Diagnosis!.LimitingConstraints);
        Assert.Contains("one after another", outcome.Diagnosis.Explanation);
    }

    [Fact]
    public void A_search_with_results_has_no_diagnosis()
    {
        var (snapshot, fake) = Scenario();

        var outcome = new SearchPipeline(fake, new RankingEngine()).Search(snapshot, Query());

        Assert.NotEmpty(outcome.Hits);
        Assert.Null(outcome.Diagnosis);
    }

    [Fact]
    public void Diagnose_returns_null_when_there_are_hits()
    {
        var funnel = new[] { new StageCount("Category", 3) };

        Assert.Null(SearchDiagnoser.Diagnose(Query(), funnel, Array.Empty<IndependentCount>(), hitCount: 2));
    }

    [Fact]
    public void Survivors_that_could_not_be_ranked_are_reported_honestly()
    {
        var funnel = new[] { new StageCount("Category", 3), new StageCount("Skills", 3) };

        var diagnosis = SearchDiagnoser.Diagnose(Query(), funnel, Array.Empty<IndependentCount>(), hitCount: 0);

        Assert.Empty(diagnosis!.LimitingConstraints);
        Assert.Contains("ranked", diagnosis.Explanation);
    }

    [Fact]
    public void Diagnosis_text_reaches_the_core_search_response()
    {
        var snapshot = BuildSnapshot(P(1, price: 2000m));
        var query = Query();
        query.Budget = 1000m;

        var outcome = Run(snapshot, query);

        Assert.Equal(new[] { outcome.Diagnosis!.Explanation }, outcome.ToSearchResponse().FailureDiagnoses);
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        var funnel = Array.Empty<StageCount>();
        var independent = Array.Empty<IndependentCount>();

        Assert.Throws<ArgumentNullException>(() => SearchDiagnoser.Diagnose(null!, funnel, independent, 0));
        Assert.Throws<ArgumentNullException>(() => SearchDiagnoser.Diagnose(Query(), null!, independent, 0));
        Assert.Throws<ArgumentNullException>(() => SearchDiagnoser.Diagnose(Query(), funnel, null!, 0));
    }
}