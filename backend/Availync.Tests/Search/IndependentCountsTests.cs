using Availync.Engine.Ranking;
using Availync.Engine.Search;
using Xunit;
using static Availync.Tests.Search.SearchTestKit;

namespace Availync.Tests.Search;

public class IndependentCountsTests
{
    private static SearchPipelineOptions ReorderedOptions(bool independent = true) => new()
    {
        FilterOrder = new[]
        {
            SearchConstraint.Budget, SearchConstraint.MinExperience,
            SearchConstraint.MinRating, SearchConstraint.Availability
        },
        ComputeIndependentCounts = independent
    };

    [Fact]
    public void Each_constraint_is_counted_alone_against_the_category()
    {
        var (snapshot, fake) = Scenario();

        var outcome = new SearchPipeline(fake, new RankingEngine()).Search(snapshot, FullQuery());

        // 7 providers are in the category and each constraint alone removes exactly one of them.
        Assert.Equal(
            "Category:7,Skills:6,Location:6,Availability:6,MinRating:6,MinExperience:6,Budget:6",
            IndependentText(outcome));

        // The cumulative funnel for the same search keeps shrinking, which is the difference.
        Assert.Equal(
            "Category:7,Skills:6,Location:5,Availability:4,MinRating:3,MinExperience:2,Budget:1",
            FunnelText(outcome));
    }

    [Fact]
    public void Independent_counts_do_not_depend_on_the_filter_order()
    {
        var (snapshot, defaultFake) = Scenario();
        var (_, reorderedFake) = Scenario();

        var defaultOutcome = new SearchPipeline(defaultFake, new RankingEngine()).Search(snapshot, FullQuery());
        var reorderedOutcome = new SearchPipeline(reorderedFake, new RankingEngine(), ReorderedOptions())
            .Search(snapshot, FullQuery());

        Assert.Equal(IndependentText(defaultOutcome), IndependentText(reorderedOutcome));
        Assert.NotEqual(FunnelText(defaultOutcome), FunnelText(reorderedOutcome));
    }

    [Fact]
    public void One_failing_constraint_shows_up_as_zero_in_both_views()
    {
        // Three providers that only fail on budget.
        var snapshot = BuildSnapshot(P(1, price: 2000m), P(2, price: 2000m), P(3, price: 2000m));
        var query = Query();
        query.Budget = 1000m;

        var outcome = new SearchPipeline(new FakeAvailability(), new RankingEngine()).Search(snapshot, query);

        Assert.Equal("Category:3,Skills:3,Location:3,Budget:0", IndependentText(outcome));
        Assert.Equal("Category:3,Skills:3,Location:3,Budget:0", FunnelText(outcome));
        Assert.Empty(outcome.Hits);
    }

    [Fact]
    public void Constraints_the_customer_did_not_set_are_left_out()
    {
        var (snapshot, fake) = Scenario();
        var query = Query();
        query.RequiredSkillIds = new HashSet<int>();

        var outcome = new SearchPipeline(fake, new RankingEngine()).Search(snapshot, query);

        Assert.Equal("Category:7,Location:6", IndependentText(outcome));
    }

    [Fact]
    public void Independent_counts_can_be_switched_off()
    {
        var (snapshot, fake) = Scenario();

        var outcome = new SearchPipeline(fake, new RankingEngine(),
            new SearchPipelineOptions { ComputeIndependentCounts = false }).Search(snapshot, FullQuery());

        Assert.Empty(outcome.IndependentCounts);
        Assert.NotEmpty(outcome.Funnel);
    }

    [Fact]
    public void Independent_counts_cost_extra_availability_checks()
    {
        var (snapshot, withFake) = Scenario();
        var (_, withoutFake) = Scenario();

        new SearchPipeline(withFake, new RankingEngine()).Search(snapshot, FullQuery());
        new SearchPipeline(withoutFake, new RankingEngine(),
            new SearchPipelineOptions { ComputeIndependentCounts = false }).Search(snapshot, FullQuery());

        Assert.Equal(5, withoutFake.Calls);       // only the 5 providers that passed Location
        Assert.Equal(5 + 7, withFake.Calls);      // plus all 7 category providers
    }

    [Fact]
    public void Every_independent_count_is_at_least_the_final_survivor_count()
    {
        var (snapshot, fake) = Scenario();

        var outcome = new SearchPipeline(fake, new RankingEngine()).Search(snapshot, FullQuery());

        int survivors = outcome.Funnel[^1].CandidatesPassed;
        Assert.All(outcome.IndependentCounts, c => Assert.True(c.PassingAlone >= survivors));
    }
}