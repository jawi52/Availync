using Availync.Core.Models;

namespace Availync.Engine.TeamBuilder;

/// <summary>
/// Greedy weighted Set Cover over caller-supplied provider candidates.
/// A provider's fixed package cost is the sum of its cheapest numeric listing
/// estimates for all required categories it offers. Quote-only listings are
/// not selectable because they have no numeric weight.
/// </summary>
public sealed class GreedyWeightedSetCover
{
    private sealed record PricedListing(
        int CategoryId,
        decimal Cost,
        PricingModel PriceModel);

    private sealed record PricedProvider(
        int ProviderId,
        decimal PackageCost,
        IReadOnlyDictionary<int, PricedListing> Listings);

    public TeamBuilderResult Build(TeamBuilderInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var required = input.RequiredCategoryIds
            .Where(id => id > 0)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

        if (required.Length == 0)
        {
            return new TeamBuilderResult(
                Array.Empty<SelectedTeamProvider>(),
                Array.Empty<UncoveredTeamCategory>(),
                0m,
                "No valid service categories were requested.");
        }

        var requiredSet = required.ToHashSet();
        var candidates = PrepareCandidates(input.Candidates, requiredSet);
        var covered = new HashSet<int>();
        var selected = new List<SelectedTeamProvider>();
        decimal totalCost = 0m;

        // Each successful iteration covers at least one new category,
        // so the loop can run no more than |required categories| times.
        while (covered.Count < required.Length)
        {
            PricedProvider? best = null;
            int bestGain = 0;

            foreach (var candidate in candidates)
            {
                if (selected.Any(item => item.ProviderId == candidate.ProviderId))
                    continue;

                int gain = candidate.Listings.Keys.Count(id => !covered.Contains(id));
                if (gain == 0)
                    continue;

                if (best is null || IsBetter(candidate, gain, best, bestGain))
                {
                    best = candidate;
                    bestGain = gain;
                }
            }

            if (best is null)
                break;

            var newlyCovered = best.Listings.Values
                .Where(listing => !covered.Contains(listing.CategoryId))
                .OrderBy(listing => listing.CategoryId)
                .ToArray();

            var assignments = newlyCovered
                .Select(listing => new TeamCategoryAssignment(
                    listing.CategoryId,
                    listing.Cost,
                    listing.PriceModel))
                .ToArray();

            foreach (var assignment in assignments)
                covered.Add(assignment.CategoryId);

            // Package cost is fixed for the selected provider, matching weighted Set Cover.
            selected.Add(new SelectedTeamProvider(
                best.ProviderId,
                best.PackageCost,
                assignments));
            totalCost += best.PackageCost;
        }

        var uncovered = required
            .Where(id => !covered.Contains(id))
            .Select(id => new UncoveredTeamCategory(
                id,
                ExplainUncovered(id, input.Candidates)))
            .ToArray();

        string explanation = uncovered.Length == 0
            ? $"Selected {selected.Count} provider(s) to cover all {required.Length} requested service categories. " +
              "The greedy weighted Set Cover result is an approximation, not a guaranteed minimum-cost team."
            : $"Selected {selected.Count} provider(s). {uncovered.Length} requested service category/categories could not be covered by a candidate with a usable numeric price estimate.";

        return new TeamBuilderResult(selected, uncovered, totalCost, explanation);
    }

    private static IReadOnlyList<PricedProvider> PrepareCandidates(
        IReadOnlyCollection<TeamProviderCandidate> candidates,
        HashSet<int> required)
    {
        var result = new List<PricedProvider>();

        foreach (var candidate in candidates
                     .Where(c => c.ProviderId > 0)
                     .OrderBy(c => c.ProviderId))
        {
            var listings = new Dictionary<int, PricedListing>();

            foreach (var listing in candidate.Listings
                         .Where(l => required.Contains(l.CategoryId))
                         .OrderBy(l => l.CategoryId)
                         .ThenBy(l => l.PriceAmount))
            {
                if (!TryEstimate(listing, out decimal estimate))
                    continue;

                var priced = new PricedListing(
                    listing.CategoryId,
                    estimate,
                    listing.PriceModel);

                // Duplicate listings are resolved deterministically to the cheapest estimate.
                if (!listings.TryGetValue(listing.CategoryId, out var current) ||
                    priced.Cost < current.Cost ||
                    (priced.Cost == current.Cost &&
                     (int)priced.PriceModel < (int)current.PriceModel))
                {
                    listings[listing.CategoryId] = priced;
                }
            }

            if (listings.Count == 0)
                continue;

            result.Add(new PricedProvider(
                candidate.ProviderId,
                listings.Values.Sum(item => item.Cost),
                listings));
        }

        return result;
    }

    private static bool TryEstimate(TeamListing listing, out decimal estimate)
    {
        estimate = 0m;

        if (listing.PriceAmount is null || listing.PriceAmount.Value < 0m)
            return false;

        switch (listing.PriceModel)
        {
            case PricingModel.Fixed:
            case PricingModel.Starting:
                estimate = listing.PriceAmount.Value;
                return true;

            case PricingModel.Hourly:
                // No duration is available in v1, so report a one-hour estimate.
                estimate = listing.PriceAmount.Value;
                return true;

            case PricingModel.Quote:
            default:
                return false;
        }
    }

    private static bool IsBetter(
        PricedProvider candidate,
        int candidateGain,
        PricedProvider current,
        int currentGain)
    {
        // A free package has an infinite gain/cost ratio; break free-provider ties by gain then ID.
        bool candidateFree = candidate.PackageCost == 0m;
        bool currentFree = current.PackageCost == 0m;

        if (candidateFree != currentFree)
            return candidateFree;

        if (candidateFree)
        {
            if (candidateGain != currentGain)
                return candidateGain > currentGain;

            return candidate.ProviderId < current.ProviderId;
        }

        decimal candidateRatio = candidateGain / candidate.PackageCost;
        decimal currentRatio = currentGain / current.PackageCost;

        if (candidateRatio != currentRatio)
            return candidateRatio > currentRatio;

        if (candidate.PackageCost != current.PackageCost)
            return candidate.PackageCost < current.PackageCost;

        if (candidateGain != currentGain)
            return candidateGain > currentGain;

        return candidate.ProviderId < current.ProviderId;
    }

    private static string ExplainUncovered(
        int categoryId,
        IReadOnlyCollection<TeamProviderCandidate> candidates)
    {
        bool anyListing = candidates.Any(candidate =>
            candidate.Listings.Any(listing => listing.CategoryId == categoryId));

        bool quoteOnly = candidates
            .SelectMany(candidate => candidate.Listings)
            .Any(listing =>
                listing.CategoryId == categoryId &&
                (listing.PriceModel == PricingModel.Quote ||
                 listing.PriceAmount is null));

        if (!anyListing)
            return "No candidate provider supplied a listing for this category.";

        if (quoteOnly)
            return "Available listings require a quote or have no numeric price estimate, so they cannot be ranked by price.";

        return "No candidate with a valid non-negative numeric price estimate can cover this category.";
    }
}
