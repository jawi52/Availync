using Availync.Core.Models;
using Availync.Engine.Ranking;
using Xunit;

namespace Availync.Tests.Ranking;

public class RankingEngineTests
{
    private const int Category = 1;

    private static Provider MakeProvider(int id, double lat = 31.52, double lon = 74.36,
        double rating = 4.0, int reviews = 10, int jobs = 10, int? years = 5,
        PricingModel model = PricingModel.Fixed, decimal? price = 500, int[]? skills = null)
    {
        var p = new Provider
        {
            Id = id,
            Name = "P" + id,
            Latitude = lat,
            Longitude = lon,
            ServiceRadiusKm = 20,
            RatingAvg = rating,
            ReviewCount = reviews,
            CompletedJobs = jobs,
            ClaimedExperienceYears = years
        };
        p.Services[Category] = new ProviderServiceListing(
            id, Category, "Service", model, price, new HashSet<int>(skills ?? new[] { 1 }));
        return p;
    }

    private static SearchQuery MakeQuery(int topK = 10, decimal? budget = null) => new()
    {
        CategoryId = Category,
        RequiredSkillIds = new HashSet<int> { 1 },
        CustomerLatitude = 31.5204,
        CustomerLongitude = 74.3587,
        SearchRadiusKm = 10,
        Budget = budget,
        TopK = topK
    };

    // 200 providers with fixed-seed random attributes, all within a few km of the customer.
    private static List<Provider> RandomProviders(int n, int seed)
    {
        var rnd = new Random(seed);
        var list = new List<Provider>();
        for (int i = 1; i <= n; i++)
            list.Add(MakeProvider(i,
                lat: 31.5204 + (rnd.NextDouble() - 0.5) * 0.08,
                lon: 74.3587 + (rnd.NextDouble() - 0.5) * 0.08,
                rating: 1 + rnd.NextDouble() * 4,
                reviews: rnd.Next(0, 60),
                jobs: rnd.Next(0, 80),
                years: rnd.Next(0, 3) == 0 ? null : rnd.Next(0, 25),
                skills: new[] { 1, 2, 3 }.Take(rnd.Next(1, 4)).ToArray()));
        return list;
    }

    [Fact]
    public void Every_result_has_non_empty_reasons()
    {
        var response = new RankingEngine().Search(MakeQuery(), RandomProviders(50, 1));
        Assert.NotEmpty(response.Results);
        foreach (var r in response.Results)
        {
            Assert.True(r.ScoreExplanations.Count >= 3);
            Assert.All(r.ScoreExplanations, text => Assert.False(string.IsNullOrWhiteSpace(text)));
            Assert.Contains(r.ScoreExplanations, text => text.Contains("km away"));
        }
    }

    [Fact]
    public void Results_are_sorted_best_first_and_limited_to_topk()
    {
        var response = new RankingEngine().Search(MakeQuery(topK: 7), RandomProviders(200, 2));
        Assert.Equal(7, response.Results.Count);
        for (int i = 1; i < response.Results.Count; i++)
            Assert.True(response.Results[i - 1].RankingScore >= response.Results[i].RankingScore);
    }

    [Fact]
    public void Engine_topk_is_the_prefix_of_the_full_sorted_list()
    {
        var providers = RandomProviders(200, 3);
        var engine = new RankingEngine();
        var full = engine.Search(MakeQuery(topK: 1000), providers).Results.Select(r => r.ProviderId).ToList();

        foreach (int k in new[] { 1, 5, 10, 50 })
        {
            var top = engine.Search(MakeQuery(topK: k), providers).Results.Select(r => r.ProviderId).ToList();
            Assert.Equal(full.Take(k).ToList(), top);
        }
    }

    [Fact]
    public void Same_input_in_different_order_gives_the_same_ranking()
    {
        var providers = RandomProviders(100, 4);
        var engine = new RankingEngine();
        var baseline = engine.Search(MakeQuery(), providers).Results.Select(r => r.ProviderId).ToList();

        for (int seed = 50; seed < 60; seed++)
        {
            var rnd = new Random(seed);
            var shuffled = providers.OrderBy(_ => rnd.Next()).ToList();
            Assert.Equal(baseline, engine.Search(MakeQuery(), shuffled).Results.Select(r => r.ProviderId).ToList());
        }
    }

    [Fact]
    public void Experienced_but_unproven_provider_does_not_outrank_proven_provider()
    {
        var unproven = MakeProvider(1, rating: 5.0, reviews: 2, jobs: 2, years: 10);
        var proven = MakeProvider(2, rating: 4.7, reviews: 38, jobs: 38, years: 4);
        var results = new RankingEngine().Search(MakeQuery(), new[] { unproven, proven }).Results;
        Assert.Equal(2, results[0].ProviderId);
    }

    [Fact]
    public void Over_budget_provider_is_excluded()
    {
        var cheap = MakeProvider(1, price: 800);
        var expensive = MakeProvider(2, price: 2000);
        var results = new RankingEngine().Search(MakeQuery(budget: 1000), new[] { cheap, expensive }).Results;
        Assert.Single(results);
        Assert.Equal(1, results[0].ProviderId);
    }

    [Fact]
    public void Quote_required_provider_is_kept_and_labelled()
    {
        var quote = MakeProvider(1, model: PricingModel.Quote, price: null);
        var results = new RankingEngine().Search(MakeQuery(budget: 1000), new[] { quote }).Results;
        Assert.Single(results);
        Assert.Equal(BudgetStatus.QuoteRequired, results[0].BudgetStatus);
        Assert.Null(results[0].QuotedPrice);
    }

    [Fact]
    public void Without_a_budget_no_reason_mentions_budget()
    {
        var results = new RankingEngine().Search(MakeQuery(budget: null), new[] { MakeProvider(1) }).Results;
        Assert.DoesNotContain(results[0].ScoreExplanations, t => t.Contains("budget", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Candidate_without_a_listing_for_the_category_is_skipped()
    {
        var broken = MakeProvider(1);
        broken.Services.Clear();
        var results = new RankingEngine().Search(MakeQuery(), new[] { broken, MakeProvider(2) }).Results;
        Assert.Single(results);
        Assert.Equal(2, results[0].ProviderId);
    }

    [Fact]
    public void Empty_candidates_and_topk_zero_return_no_results()
    {
        var engine = new RankingEngine();
        Assert.Empty(engine.Search(MakeQuery(), new List<Provider>()).Results);
        Assert.Empty(engine.Search(MakeQuery(topK: 0), new[] { MakeProvider(1) }).Results);
    }

    [Fact]
    public void Null_arguments_throw()
    {
        var engine = new RankingEngine();
        Assert.Throws<ArgumentNullException>(() => engine.Search(null!, new List<Provider>()));
        Assert.Throws<ArgumentNullException>(() => engine.Search(MakeQuery(), null!));
    }

    [Theory]
    [InlineData(PricingModel.Fixed, 500, 1000, BudgetStatus.WithinBudget)]
    [InlineData(PricingModel.Fixed, 1000, 1000, BudgetStatus.WithinBudget)]   // equal to budget fits
    [InlineData(PricingModel.Fixed, 1500, 1000, BudgetStatus.OverBudget)]
    [InlineData(PricingModel.Starting, 500, 1000, BudgetStatus.PotentiallyWithinBudget)]
    [InlineData(PricingModel.Hourly, 500, 1000, BudgetStatus.PotentiallyWithinBudget)]
    [InlineData(PricingModel.Starting, 1500, 1000, BudgetStatus.OverBudget)]
    [InlineData(PricingModel.Quote, null, 1000, BudgetStatus.QuoteRequired)]
    public void Budget_classifier_rules(PricingModel model, int? price, int budget, BudgetStatus expected)
    {
        var listing = new ProviderServiceListing(1, Category, "x", model,
            price is null ? null : (decimal)price.Value, new HashSet<int>());
        Assert.Equal(expected, BudgetClassifier.Classify(listing, budget));
    }
}