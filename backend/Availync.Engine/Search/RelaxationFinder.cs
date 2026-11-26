using Availync.Core.Models;
using Availync.Engine.Indexing;

namespace Availync.Engine.Search;

/// <summary>Step sizes and caps for relaxation. Defaults follow the project guide.</summary>
public sealed record RelaxationOptions
{
    public double RadiusStepKm { get; init; } = 2.0;
    public double MaxRadiusKm { get; init; } = 30.0;
    public double RatingStep { get; init; } = 0.1;
    public double MinRatingFloor { get; init; } = 1.0;
    public decimal BudgetStepFraction { get; init; } = 0.10m;        // +10% per step
    public decimal MaxBudgetIncreaseFraction { get; init; } = 1.0m;  // never more than +100%

    public void Validate()
    {
        // The minimum step sizes stop a tiny step from causing millions of trials.
        if (!double.IsFinite(RadiusStepKm) || RadiusStepKm < 0.1)
            throw new ArgumentException("RadiusStepKm must be at least 0.1.");
        if (!double.IsFinite(MaxRadiusKm) || MaxRadiusKm <= 0 || MaxRadiusKm > 200)
            throw new ArgumentException("MaxRadiusKm must be greater than 0 and no more than 200.");
        if (!double.IsFinite(RatingStep) || RatingStep < 0.01)
            throw new ArgumentException("RatingStep must be at least 0.01.");
        if (!double.IsFinite(MinRatingFloor) || MinRatingFloor < 0 || MinRatingFloor > 5)
            throw new ArgumentException("MinRatingFloor must be between 0 and 5.");
        if (BudgetStepFraction < 0.01m)
            throw new ArgumentException("BudgetStepFraction must be at least 0.01.");
        if (MaxBudgetIncreaseFraction <= 0m)
            throw new ArgumentException("MaxBudgetIncreaseFraction must be greater than 0.");
    }
}

/// <summary>
/// Finds the smallest loosening of each requirement that gives MORE providers than the original
/// search. It only SUGGESTS. It never applies anything and never changes the query it is given.
///
/// How: for each loosenable requirement, try one small step at a time with everything else
/// unchanged. Loosening can only add providers, never remove them, so the first step that helps
/// is the smallest step that helps. (Because the count only grows, binary search could find it
/// with fewer trials; we use a plain loop because it is easier to explain.)
///
/// It gets a "count matches" function instead of the whole pipeline, so the stepping logic can be
/// tested with a fake counter.
/// </summary>
public sealed class RelaxationFinder
{
    private readonly Func<SearchSnapshot, SearchQuery, int> _countMatches;
    private readonly RelaxationOptions _options;

    public RelaxationFinder(
        Func<SearchSnapshot, SearchQuery, int> countMatches,
        RelaxationOptions? options = null)
    {
        _countMatches = countMatches ?? throw new ArgumentNullException(nameof(countMatches));
        _options = options ?? new RelaxationOptions();
        _options.Validate();
    }

    /// <summary>
    /// Returns zero or more suggestions in a fixed order: radius, minimum rating, budget, time window.
    /// A requirement the customer did not set is never suggested. An invalid query gives no suggestions.
    /// </summary>
    public IReadOnlyList<RelaxationSuggestion> Suggest(SearchSnapshot snapshot, SearchQuery query)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(query);

        if (!SearchQueryValidator.IsValid(query))
            return Array.Empty<RelaxationSuggestion>();

        int baseline = _countMatches(snapshot, query);

        var candidates = new RelaxationSuggestion?[]
        {
            TryRadius(snapshot, query, baseline),
            TryMinRating(snapshot, query, baseline),
            TryBudget(snapshot, query, baseline),
            TryTimeWindow(snapshot, query, baseline)
        };

        return candidates.Where(c => c is not null).Select(c => c!).ToList();
    }

    private RelaxationSuggestion? TryRadius(SearchSnapshot snapshot, SearchQuery query, int baseline)
    {
        for (int k = 1; ; k++)
        {
            // Counting steps (k * step) avoids the drift of repeatedly adding a double.
            double radius = query.SearchRadiusKm + k * _options.RadiusStepKm;
            if (radius > _options.MaxRadiusKm + 1e-9) return null;

            var overrides = new SearchOverrides(SearchRadiusKm: radius);
            int count = _countMatches(snapshot, QueryOverrides.Apply(query, overrides));
            if (count > baseline)
            {
                return new RelaxationSuggestion(RelaxationKind.Radius,
                    FormattableString.Invariant(
                        $"Increase the search radius from {query.SearchRadiusKm:0.##} km to {radius:0.##} km: {Providers(count)}."),
                    count, overrides);
            }
        }
    }

    private RelaxationSuggestion? TryMinRating(SearchSnapshot snapshot, SearchQuery query, int baseline)
    {
        if (query.MinRating is not { } minRating) return null; // the customer set no minimum

        for (int k = 1; ; k++)
        {
            double rating = Math.Round(minRating - k * _options.RatingStep, 2);
            if (rating < _options.MinRatingFloor - 1e-9) return null;

            var overrides = new SearchOverrides(MinRating: rating);
            int count = _countMatches(snapshot, QueryOverrides.Apply(query, overrides));
            if (count > baseline)
            {
                return new RelaxationSuggestion(RelaxationKind.MinRating,
                    FormattableString.Invariant(
                        $"Lower the minimum rating from {minRating:0.0#} to {rating:0.0#}: {Providers(count)}."),
                    count, overrides);
            }
        }
    }

    private RelaxationSuggestion? TryBudget(SearchSnapshot snapshot, SearchQuery query, int baseline)
    {
        if (query.Budget is not { } budget || budget <= 0m) return null; // no budget, or nothing to scale

        for (int k = 1; ; k++)
        {
            decimal fraction = k * _options.BudgetStepFraction;
            if (fraction > _options.MaxBudgetIncreaseFraction) return null;

            decimal newBudget = Math.Round(budget * (1 + fraction), 0, MidpointRounding.AwayFromZero);

            var overrides = new SearchOverrides(Budget: newBudget);
            int count = _countMatches(snapshot, QueryOverrides.Apply(query, overrides));
            if (count > baseline)
            {
                return new RelaxationSuggestion(RelaxationKind.Budget,
                    FormattableString.Invariant(
                        $"Increase the budget from PKR {budget:N0} to PKR {newBudget:N0} (+{fraction * 100:0.##}%): {Providers(count)}."),
                    count, overrides);
            }
        }
    }

    // Advice only: we cannot choose a new time for the customer, so Overrides stays null.
    private RelaxationSuggestion? TryTimeWindow(SearchSnapshot snapshot, SearchQuery query, int baseline)
    {
        if (query.RequestedStartUtc is null || query.RequestedEndUtc is null) return null;

        int count = _countMatches(snapshot, QueryOverrides.WithoutTimeWindow(query));
        if (count <= baseline) return null;

        return new RelaxationSuggestion(RelaxationKind.TimeWindow,
            FormattableString.Invariant(
                $"Without a fixed time, {Providers(count)} would match. Try another day or time."),
            count, null);
    }

    private static string Providers(int count) => count == 1 ? "1 provider" : $"{count} providers";
}