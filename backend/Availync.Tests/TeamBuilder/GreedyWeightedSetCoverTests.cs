using Availync.Core.Models;
using Availync.Engine.TeamBuilder;
using Xunit.Abstractions;

namespace Availync.Tests.TeamBuilder;

public sealed class GreedyWeightedSetCoverTests(ITestOutputHelper output)
{
    private readonly GreedyWeightedSetCover _algorithm = new();

    private static TeamProviderCandidate Provider(
        int id,
        params (int Category, decimal Cost)[] listings) =>
        new(id, listings.Select(item =>
            new TeamListing(item.Category, PricingModel.Fixed, item.Cost)).ToArray());

    [Fact]
    public void Selects_a_team_that_covers_all_required_categories()
    {
        var result = _algorithm.Build(new TeamBuilderInput(
            new[] { 1, 2, 3, 4 },
            new[]
            {
                Provider(10, (1, 40), (2, 40)),
                Provider(20, (3, 80), (4, 80)),
                Provider(30, (1, 100)),
                Provider(40, (2, 100))
            }));

        Assert.Empty(result.Uncovered);
        Assert.Equal(new[] { 10, 20 }, result.Team.Select(p => p.ProviderId));
        Assert.Equal(240m, result.TotalEstimatedCost);
        Assert.Equal(new[] { 1, 2 }, result.Team[0].Covers.Select(c => c.CategoryId));
    }

    [Fact]
    public void One_provider_can_cover_everything()
    {
        var result = _algorithm.Build(new TeamBuilderInput(
            new[] { 1, 2, 3 },
            new[]
            {
                Provider(7, (1, 20), (2, 30), (3, 40))
            }));

        var provider = Assert.Single(result.Team);
        Assert.Equal(7, provider.ProviderId);
        Assert.Equal(90m, result.TotalEstimatedCost);
        Assert.Empty(result.Uncovered);
    }

    [Fact]
    public void Reports_categories_without_candidates_and_quote_only_prices()
    {
        var result = _algorithm.Build(new TeamBuilderInput(
            new[] { 1, 2, 3 },
            new[]
            {
                new TeamProviderCandidate(5, new[]
                {
                    new TeamListing(2, PricingModel.Quote, null)
                })
            }));

        Assert.Empty(result.Team);
        Assert.Equal(new[] { 1, 2, 3 }, result.Uncovered.Select(x => x.CategoryId));
        Assert.Contains("No candidate", result.Uncovered[0].Reason);
        Assert.Contains("quote", result.Uncovered[1].Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Handles_starting_and_hourly_estimates_and_ignores_negative_amounts()
    {
        var result = _algorithm.Build(new TeamBuilderInput(
            new[] { 1, 2, 3 },
            new[]
            {
                new TeamProviderCandidate(1, new[]
                {
                    new TeamListing(1, PricingModel.Starting, 100m),
                    new TeamListing(2, PricingModel.Hourly, 50m),
                    new TeamListing(3, PricingModel.Fixed, -1m)
                })
            }));

        Assert.Equal(150m, result.TotalEstimatedCost);
        Assert.Equal(new[] { 1, 2 }, result.Team.Single().Covers.Select(x => x.CategoryId));
        Assert.Single(result.Uncovered);
    }

    [Fact]
    public void Tie_breaking_is_deterministic()
    {
        var input = new TeamBuilderInput(
            new[] { 1, 2 },
            new[]
            {
                Provider(9, (1, 10), (2, 10)),
                Provider(3, (1, 10), (2, 10))
            });

        var first = _algorithm.Build(input);
        var second = _algorithm.Build(input);

        Assert.Equal(first.Team.Select(x => x.ProviderId),
            second.Team.Select(x => x.ProviderId));
        Assert.Equal(3, Assert.Single(first.Team).ProviderId);
    }

    [Fact]
    public void Greedy_is_compared_with_brute_force_on_seeded_small_instances()
    {
        const int seed = 73191;
        const int instances = 250;
        var random = new Random(seed);
        int comparable = 0;
        int greedyWorse = 0;
        decimal totalRelativeGap = 0m;
        decimal maximumRelativeGap = 0m;

        for (int instance = 0; instance < instances; instance++)
        {
            const int requirementCount = 5;
            const int providerCount = 8;
            var required = Enumerable.Range(1, requirementCount).ToArray();
            var candidates = new List<TeamProviderCandidate>();

            for (int providerId = 1; providerId <= providerCount; providerId++)
            {
                var listings = required
                    .Where(_ => random.NextDouble() < 0.48)
                    .Select(category => new TeamListing(
                        category,
                        PricingModel.Fixed,
                        random.Next(10, 101)))
                    .ToArray();

                candidates.Add(new TeamProviderCandidate(providerId, listings));
            }

            decimal optimum = BruteForceMinimumCost(required, candidates);
            if (optimum == decimal.MaxValue)
                continue;

            var greedy = _algorithm.Build(new TeamBuilderInput(required, candidates));
            Assert.Empty(greedy.Uncovered);
            Assert.True(greedy.TotalEstimatedCost >= optimum);

            comparable++;
            if (greedy.TotalEstimatedCost > optimum)
                greedyWorse++;

            decimal gap = (greedy.TotalEstimatedCost - optimum) / optimum;
            totalRelativeGap += gap;
            maximumRelativeGap = Math.Max(maximumRelativeGap, gap);
        }

        Assert.True(comparable > 0);
        output.WriteLine(
            $"Seed={seed}; generated={instances}; coverable={comparable}; " +
            $"greedy-worse={greedyWorse}; average-relative-gap={totalRelativeGap / comparable:P2}; " +
            $"maximum-relative-gap={maximumRelativeGap:P2}");
    }

    private static decimal BruteForceMinimumCost(
        IReadOnlyCollection<int> required,
        IReadOnlyList<TeamProviderCandidate> candidates)
    {
        decimal best = decimal.MaxValue;
        int combinations = 1 << candidates.Count;

        for (int mask = 0; mask < combinations; mask++)
        {
            var covered = new HashSet<int>();
            decimal cost = 0m;

            for (int index = 0; index < candidates.Count; index++)
            {
                if ((mask & (1 << index)) == 0)
                    continue;

                var candidate = candidates[index];
                var priced = candidate.Listings
                    .Where(listing => required.Contains(listing.CategoryId) &&
                                      listing.PriceModel != PricingModel.Quote &&
                                      listing.PriceAmount is >= 0m)
                    .GroupBy(listing => listing.CategoryId)
                    .Select(group => group.Min(listing => listing.PriceAmount!.Value))
                    .ToArray();

                if (priced.Length == 0)
                    continue;

                cost += priced.Sum();
                foreach (var category in candidate.Listings.Select(x => x.CategoryId))
                    if (required.Contains(category))
                        covered.Add(category);
            }

            if (required.All(covered.Contains))
                best = Math.Min(best, cost);
        }

        return best;
    }
}
