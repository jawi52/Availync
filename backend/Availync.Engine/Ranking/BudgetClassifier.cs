using Availync.Core.Models;

namespace Availync.Engine.Ranking;

/// <summary>
/// Pure function: listing + customer budget -> BudgetStatus.
/// Public because U2's pipeline and counters will reuse it.
/// </summary>
public static class BudgetClassifier
{
    public static BudgetStatus Classify(ProviderServiceListing listing, decimal? budget)
    {
        // A "Quote" provider has no price, so we cannot compare. They must not disappear.
        if (listing.PriceModel == PricingModel.Quote || listing.PriceAmount is null)
            return BudgetStatus.QuoteRequired;

        // No customer budget: nothing to exceed. The status is only used for scoring here,
        // and the engine writes no budget reason in this case.
        if (budget is null)
            return listing.PriceModel == PricingModel.Fixed
                ? BudgetStatus.WithinBudget
                : BudgetStatus.PotentiallyWithinBudget;

        bool fits = listing.PriceAmount.Value <= budget.Value;
        if (!fits) return BudgetStatus.OverBudget;

        // Fixed price is the final price. Starting/Hourly prices can grow, so "potentially".
        return listing.PriceModel == PricingModel.Fixed
            ? BudgetStatus.WithinBudget
            : BudgetStatus.PotentiallyWithinBudget;
    }
}