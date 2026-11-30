using Availync.Core.Models;

namespace Availync.Engine.Ranking;

public static class BudgetClassifier
{
    public static BudgetStatus Classify(ProviderServiceListing listing, decimal? budget)
    {

        if (listing.PriceModel == PricingModel.Quote || listing.PriceAmount is null)
            return BudgetStatus.QuoteRequired;

        if (budget is null)
            return listing.PriceModel == PricingModel.Fixed
                ? BudgetStatus.WithinBudget
                : BudgetStatus.PotentiallyWithinBudget;

        bool fits = listing.PriceAmount.Value <= budget.Value;
        if (!fits) return BudgetStatus.OverBudget;

        return listing.PriceModel == PricingModel.Fixed
            ? BudgetStatus.WithinBudget
            : BudgetStatus.PotentiallyWithinBudget;
    }
}
