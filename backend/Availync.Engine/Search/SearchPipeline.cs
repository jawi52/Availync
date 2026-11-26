using Availync.Core.Contracts;
using Availync.Core.Models;
using Availync.Engine.Indexing;
using Availync.Engine.Ranking;
using Availync.Engine.Spatial;

namespace Availync.Engine.Search;

/// <summary>
/// The order of the filters that run AFTER the three index-backed stages
/// (Category, Skills, Location, which always come first).
/// All four are AND filters, so the final result is the same in any order.
/// Only the funnel numbers and the amount of work change. We have NOT measured which order is fastest.
/// </summary>
public sealed record SearchPipelineOptions
{
    /// <summary>Same order as the project guide and the naive baseline.</summary>
    public static readonly IReadOnlyList<SearchConstraint> DefaultFilterOrder =
        Array.AsReadOnly(new[]
        {
            SearchConstraint.Availability,
            SearchConstraint.MinRating,
            SearchConstraint.MinExperience,
            SearchConstraint.Budget
        });

    public IReadOnlyList<SearchConstraint> FilterOrder { get; init; } = DefaultFilterOrder;

    /// <summary>
    /// When true, each constraint is also tested ALONE against the category candidates.
    /// This costs one extra pass per active constraint (availability is the expensive one),
    /// so callers that only need the results can switch it off.
    /// </summary>
    public bool ComputeIndependentCounts { get; init; } = true;

    /// <summary>Step sizes and caps for relaxation suggestions.</summary>
    public RelaxationOptions Relaxation { get; init; } = new();

    /// <summary>
    /// Relaxation suggestions are computed only when the search returned at most this many hits.
    /// 0 means "only when there are no results". -1 turns suggestions off.
    /// </summary>
    public int SuggestRelaxationsWhenHitsAtMost { get; init; } = 0;

    public void Validate()
    {
        var expected = DefaultFilterOrder.ToHashSet();
        if (FilterOrder is null || FilterOrder.Count != expected.Count || !expected.SetEquals(FilterOrder))
            throw new ArgumentException(
                "FilterOrder must contain Availability, MinRating, MinExperience and Budget exactly once each.");

        if (Relaxation is null)
            throw new ArgumentException("Relaxation options are required.");
        Relaxation.Validate();

        if (SuggestRelaxationsWhenHitsAtMost < -1)
            throw new ArgumentException("SuggestRelaxationsWhenHitsAtMost must be -1 or higher.");
    }
}

/// <summary>
/// The search pipeline: validate, index candidates, spatial candidates, exact distance check,
/// then the configurable filters, then ranking and Top-K.
///
/// It keeps no state, so many searches can run at once as long as each reads one SearchSnapshot.
/// Funnel counts are CUMULATIVE: each number is how many providers are left after that stage.
/// Independent counts test each constraint ALONE against the category candidates.
/// Two entry points: Search (exact) and SearchRelaxed (with overrides the customer accepted).
/// </summary>
public sealed class SearchPipeline
{
    private readonly IAvailabilityChecker _availability;
    private readonly IRankingEngine _ranker;
    private readonly IReadOnlyList<SearchConstraint> _filterOrder;
    private readonly bool _computeIndependentCounts;
    private readonly int _suggestWhenHitsAtMost;
    private readonly RelaxationFinder _relaxationFinder;

    public SearchPipeline(
        IAvailabilityChecker availability,
        IRankingEngine ranker,
        SearchPipelineOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(availability);
        ArgumentNullException.ThrowIfNull(ranker);

        var opts = options ?? new SearchPipelineOptions();
        opts.Validate();

        _availability = availability;
        _ranker = ranker;
        _filterOrder = opts.FilterOrder.ToArray(); // private copy: the caller cannot change it later
        _computeIndependentCounts = opts.ComputeIndependentCounts;
        _suggestWhenHitsAtMost = opts.SuggestRelaxationsWhenHitsAtMost;
        _relaxationFinder = new RelaxationFinder(CountMatches, opts.Relaxation);
    }

    /// <summary>What the retrieval and filter stages produced, before ranking.</summary>
    private sealed record StageResult(
        List<StageCount> Funnel, HashSet<int> CategoryIds, List<Provider> Survivors);

    /// <summary>Runs one exact search. The query is only read, never changed.</summary>
    public SearchOutcome Search(SearchSnapshot snapshot, SearchQuery query)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(query);

        // Stage 0: validate. A bad query stops here, before any index is touched.
        var errors = SearchQueryValidator.Validate(query);
        if (errors.Count > 0)
            return new SearchOutcome { ValidationErrors = errors };

        return BuildOutcome(snapshot, effective: query, original: query, applied: null);
    }

    /// <summary>
    /// Re-runs a search with relaxations the customer has ACCEPTED. The original query is never changed.
    /// Every result that would not have matched the ORIGINAL query is labelled with what was relaxed,
    /// so a relaxed result can never be shown as an exact match.
    /// </summary>
    public SearchOutcome SearchRelaxed(SearchSnapshot snapshot, SearchQuery query, SearchOverrides overrides)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(overrides);

        var errors = SearchQueryValidator.Validate(query);
        if (errors.Count > 0)
            return new SearchOutcome { ValidationErrors = errors };

        // An override must really LOOSEN something, or the "relaxed" label would be untrue.
        var overrideErrors = ValidateOverrides(query, overrides);
        if (overrideErrors.Count > 0)
            return new SearchOutcome { ValidationErrors = overrideErrors };

        var effective = QueryOverrides.Apply(query, overrides);

        // The relaxed values must still respect the normal limits (for example radius at most 200 km).
        var effectiveErrors = SearchQueryValidator.Validate(effective);
        if (effectiveErrors.Count > 0)
            return new SearchOutcome { ValidationErrors = effectiveErrors };

        return BuildOutcome(snapshot, effective, original: query, applied: overrides);
    }

    /// <summary>Shared by both entry points: stages, ranking, counts, diagnosis, suggestions.</summary>
    private SearchOutcome BuildOutcome(
        SearchSnapshot snapshot, SearchQuery effective, SearchQuery original, SearchOverrides? applied)
    {
        var stages = RunStages(snapshot, effective);

        // Final stage: rank the survivors and keep the best K (U1).
        var ranked = _ranker.Search(effective, stages.Survivors);

        var hits = ranked.Results.Select(match =>
        {
            var labels = applied is null
                ? new List<string>()
                : RelaxedLabels(snapshot, original, applied, match);

            // The old Core response cannot carry labels, so they also go to the front of the reasons.
            if (labels.Count > 0)
                match.ScoreExplanations.InsertRange(0, labels);

            return new SearchHit(match, labels);
        }).ToList();

        var independent = _computeIndependentCounts
            ? CountIndependently(snapshot, effective, stages.CategoryIds)
            : new List<IndependentCount>();

        // Explain an empty result using both views of the counts.
        var diagnosis = SearchDiagnoser.Diagnose(effective, stages.Funnel, independent, hits.Count);

        // Suggest loosenings only for weak EXACT searches. Suggestions are never applied automatically.
        // A relaxed search gets none: chaining relaxations would need merging several overrides.
        IReadOnlyList<RelaxationSuggestion> suggestions = applied is null && hits.Count <= _suggestWhenHitsAtMost
            ? _relaxationFinder.Suggest(snapshot, effective)
            : Array.Empty<RelaxationSuggestion>();

        return new SearchOutcome
        {
            Hits = hits,
            Funnel = stages.Funnel,
            IndependentCounts = independent,
            Diagnosis = diagnosis,
            Suggestions = suggestions,
            AppliedOverrides = applied
        };
    }

    private static List<string> ValidateOverrides(SearchQuery query, SearchOverrides overrides)
    {
        var errors = new List<string>();

        if (overrides.IsEmpty)
        {
            errors.Add("At least one relaxation must be supplied.");
            return errors;
        }

        if (overrides.SearchRadiusKm is { } radius)
        {
            if (!double.IsFinite(radius) || radius <= query.SearchRadiusKm)
                errors.Add("SearchRadiusKm can only be increased when relaxing a search.");
        }

        if (overrides.MinRating is { } minRating)
        {
            if (query.MinRating is null)
                errors.Add("MinRating cannot be relaxed because the original search had no minimum rating.");
            else if (!double.IsFinite(minRating) || minRating >= query.MinRating.Value)
                errors.Add("MinRating can only be lowered when relaxing a search.");
        }

        if (overrides.Budget is { } budget)
        {
            if (query.Budget is null)
                errors.Add("Budget cannot be relaxed because the original search had no budget.");
            else if (budget <= query.Budget.Value)
                errors.Add("Budget can only be increased when relaxing a search.");
        }

        return errors;
    }

    /// <summary>
    /// For ONE result: which accepted relaxations did this provider actually need?
    /// A provider that would also match the original query gets no label (it is an exact match).
    /// </summary>
    private static List<string> RelaxedLabels(
        SearchSnapshot snapshot, SearchQuery original, SearchOverrides applied, ProviderMatch match)
    {
        var labels = new List<string>();

        if (!snapshot.Providers.TryGetValue(match.ProviderId, out var provider))
        {
            // Should not happen. If we cannot check, we must not pass the result off as exact.
            labels.Add("Some of your requirements were relaxed for this result.");
            return labels;
        }

        if (applied.SearchRadiusKm is not null)
        {
            double distance = HaversineDistance.CalculateKm(
                original.CustomerLatitude, original.CustomerLongitude, provider.Latitude, provider.Longitude);
            if (distance > original.SearchRadiusKm)
            {
                labels.Add(FormattableString.Invariant(
                    $"Radius relaxed: {distance:0.#} km away, your original radius was {original.SearchRadiusKm:0.##} km."));
            }
        }

        if (applied.MinRating is not null && original.MinRating is { } originalRating
            && provider.RatingAvg < originalRating)
        {
            labels.Add(FormattableString.Invariant(
                $"Minimum rating relaxed: rated {provider.RatingAvg:0.0#}, your original minimum was {originalRating:0.0#}."));
        }

        if (applied.Budget is not null && original.Budget is { } originalBudget
            && provider.Services.TryGetValue(original.CategoryId, out var listing)
            && BudgetClassifier.Classify(listing, originalBudget) == BudgetStatus.OverBudget)
        {
            labels.Add(FormattableString.Invariant(
                $"Budget relaxed: priced at PKR {listing.PriceAmount ?? 0m:N0}, your original budget was PKR {originalBudget:N0}."));
        }

        return labels;
    }

    /// <summary>Stages 1 to 4+: category, skills, location, then the configurable filters.</summary>
    private StageResult RunStages(SearchSnapshot snapshot, SearchQuery query)
    {
        var funnel = new List<StageCount>();

        // Stage 1: category (hash lookup in the service index).
        var categoryIds = snapshot.ServiceIndex.GetCandidates(query.CategoryId, new HashSet<int>());
        funnel.Add(new StageCount(nameof(SearchConstraint.Category), categoryIds.Count));

        // Stage 2: skills (intersection of the per-skill sets). Skipped when no skills were asked for.
        var ids = categoryIds;
        if (query.RequiredSkillIds.Count > 0)
        {
            ids = snapshot.ServiceIndex.GetCandidates(query.CategoryId, query.RequiredSkillIds);
            funnel.Add(new StageCount(nameof(SearchConstraint.Skills), ids.Count));
        }

        // Stage 3: location = grid lookup (fast, may include false positives) + exact two-radius check.
        var located = FindLocated(snapshot, query, ids);
        funnel.Add(new StageCount(nameof(SearchConstraint.Location), located.Count));

        // Stage 4+: the configurable filters. Constraints the customer did not set are skipped.
        var survivors = located;
        foreach (var constraint in _filterOrder)
        {
            var filter = BuildFilter(constraint, query);
            if (filter is null) continue;

            survivors = survivors.Where(filter).ToList();
            funnel.Add(new StageCount(constraint.ToString(), survivors.Count));
        }

        return new StageResult(funnel, categoryIds, survivors);
    }

    /// <summary>How many providers pass every filter. Used by relaxation trials (no ranking needed).</summary>
    private int CountMatches(SearchSnapshot snapshot, SearchQuery query) =>
        RunStages(snapshot, query).Survivors.Count;

    /// <summary>
    /// Tests each active constraint ALONE against every provider in the category.
    /// The result does not depend on the filter order, which is the point.
    /// </summary>
    private List<IndependentCount> CountIndependently(
        SearchSnapshot snapshot, SearchQuery query, HashSet<int> categoryIds)
    {
        var counts = new List<IndependentCount>
        {
            new(SearchConstraint.Category, categoryIds.Count)
        };

        if (query.RequiredSkillIds.Count > 0)
        {
            int withSkills = snapshot.ServiceIndex.GetCandidates(query.CategoryId, query.RequiredSkillIds).Count;
            counts.Add(new(SearchConstraint.Skills, withSkills));
        }

        // Same location code as the funnel, but over the whole category and not only the survivors.
        counts.Add(new(SearchConstraint.Location, FindLocated(snapshot, query, categoryIds).Count));

        var categoryProviders = new List<Provider>();
        foreach (var id in categoryIds)
        {
            if (snapshot.Providers.TryGetValue(id, out var provider))
                categoryProviders.Add(provider);
        }

        // Fixed order, so the output does not change when the filter order changes.
        foreach (var constraint in SearchPipelineOptions.DefaultFilterOrder)
        {
            var filter = BuildFilter(constraint, query);
            if (filter is null) continue;
            counts.Add(new(constraint, categoryProviders.Count(filter)));
        }

        return counts;
    }

    private static List<Provider> FindLocated(SearchSnapshot snapshot, SearchQuery query, HashSet<int> ids)
    {
        // The grid is queried with the CUSTOMER's radius. The provider's own radius can only
        // remove more providers, so it is applied in the exact check below.
        var nearby = snapshot.SpatialIndex.QueryRadius(
            query.CustomerLatitude, query.CustomerLongitude, query.SearchRadiusKm);

        // Intersect by walking the smaller set and checking membership in the larger one.
        var (small, large) = ids.Count <= nearby.Count ? (ids, nearby) : (nearby, ids);

        var result = new List<Provider>();
        foreach (var id in small)
        {
            if (!large.Contains(id)) continue;
            if (!snapshot.Providers.TryGetValue(id, out var provider)) continue;

            try
            {
                if (GeographicEligibility.IsEligible(
                        query.CustomerLatitude, query.CustomerLongitude, query.SearchRadiusKm,
                        provider.Latitude, provider.Longitude, provider.ServiceRadiusKm, out _))
                {
                    result.Add(provider);
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                // Bad stored coordinates or radius: skip only this provider, not the whole search.
            }
        }

        return result;
    }

    /// <summary>Returns the test for one constraint, or null when the customer did not set it.</summary>
    private Func<Provider, bool>? BuildFilter(SearchConstraint constraint, SearchQuery query)
    {
        switch (constraint)
        {
            case SearchConstraint.Availability:
                if (query.RequestedStartUtc is { } start && query.RequestedEndUtc is { } end)
                    return provider => _availability.IsAvailable(provider, start, end);
                return null;

            case SearchConstraint.MinRating:
                // A provider with no reviews has RatingAvg 0, so it fails any minimum above 0.
                if (query.MinRating is { } minRating)
                    return provider => provider.RatingAvg >= minRating;
                return null;

            case SearchConstraint.MinExperience:
                // Unknown (null) claimed experience counts as 0 years.
                if (query.MinExperienceYears is { } minYears)
                    return provider => (provider.ClaimedExperienceYears ?? 0) >= minYears;
                return null;

            case SearchConstraint.Budget:
                // OverBudget is removed. QuoteRequired and PotentiallyWithinBudget stay.
                if (query.Budget is { } budget)
                {
                    return provider =>
                        provider.Services.TryGetValue(query.CategoryId, out var listing)
                        && BudgetClassifier.Classify(listing, budget) != BudgetStatus.OverBudget;
                }
                return null;

            default:
                return null;
        }
    }
}