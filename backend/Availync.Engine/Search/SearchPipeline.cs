using Availync.Core.Contracts;
using Availync.Core.Models;
using Availync.Engine.Availability;
using Availync.Engine.Indexing;
using Availync.Engine.Ranking;
using Availync.Engine.Spatial;

namespace Availync.Engine.Search;

public sealed record SearchPipelineOptions
{

    public static readonly IReadOnlyList<SearchConstraint> DefaultFilterOrder =
        Array.AsReadOnly(new[]
        {
            SearchConstraint.Availability,
            SearchConstraint.MinRating,
            SearchConstraint.MinExperience,
            SearchConstraint.Budget
        });

    public IReadOnlyList<SearchConstraint> FilterOrder { get; init; } = DefaultFilterOrder;

    public bool ComputeIndependentCounts { get; init; } = true;

    public RelaxationOptions Relaxation { get; init; } = new();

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
        _filterOrder = opts.FilterOrder.ToArray();
        _computeIndependentCounts = opts.ComputeIndependentCounts;
        _suggestWhenHitsAtMost = opts.SuggestRelaxationsWhenHitsAtMost;
        _relaxationFinder = new RelaxationFinder(CountMatches, opts.Relaxation);
    }

    private sealed record StageResult(
        List<StageCount> Funnel, HashSet<int> CategoryIds, List<Provider> Survivors);

    public SearchOutcome Search(SearchSnapshot snapshot, SearchQuery query)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(query);

        var errors = SearchQueryValidator.Validate(query);
        if (errors.Count > 0)
            return new SearchOutcome { ValidationErrors = errors };

        return BuildOutcome(snapshot, effective: query, original: query, applied: null);
    }

    public SearchOutcome SearchRelaxed(SearchSnapshot snapshot, SearchQuery query, SearchOverrides overrides)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(overrides);

        var errors = SearchQueryValidator.Validate(query);
        if (errors.Count > 0)
            return new SearchOutcome { ValidationErrors = errors };

        var overrideErrors = ValidateOverrides(query, overrides);
        if (overrideErrors.Count > 0)
            return new SearchOutcome { ValidationErrors = overrideErrors };

        var effective = QueryOverrides.Apply(query, overrides);

        var effectiveErrors = SearchQueryValidator.Validate(effective);
        if (effectiveErrors.Count > 0)
            return new SearchOutcome { ValidationErrors = effectiveErrors };

        return BuildOutcome(snapshot, effective, original: query, applied: overrides);
    }

    private SearchOutcome BuildOutcome(
        SearchSnapshot snapshot, SearchQuery effective, SearchQuery original, SearchOverrides? applied)
    {
        var stages = RunStages(snapshot, effective);

        var ranked = _ranker.Search(effective, stages.Survivors);

        var hits = ranked.Results.Select(match =>
        {
            var labels = applied is null
                ? new List<string>()
                : RelaxedLabels(snapshot, original, applied, match);

            if (labels.Count > 0)
                match.ScoreExplanations.InsertRange(0, labels);

            return new SearchHit(match, labels);
        }).ToList();

        // Near-miss adjacent-window availability tier: strictly ranked AFTER all exact matches.
        if (hits.Count < effective.TopK &&
            effective.AvailabilityToleranceMinutes > 0 &&
            effective.RequestedStartUtc is { } reqStart &&
            effective.RequestedEndUtc is { } reqEnd &&
            _availability is ITolerantAvailabilityChecker tolerant)
        {
            var exactIds = hits.Select(h => h.Match.ProviderId).ToHashSet();
            var nearMissResults = FindNearMissAvailabilityCandidates(
                snapshot, effective, reqStart, reqEnd, tolerant, exactIds);

            if (nearMissResults.Count > 0)
            {
                var remaining = effective.TopK - hits.Count;
                var nearMissQuery = new SearchQuery
                {
                    CategoryId = effective.CategoryId,
                    RequiredSkillIds = effective.RequiredSkillIds,
                    CustomerLatitude = effective.CustomerLatitude,
                    CustomerLongitude = effective.CustomerLongitude,
                    SearchRadiusKm = effective.SearchRadiusKm,
                    RequestedStartUtc = effective.RequestedStartUtc,
                    RequestedEndUtc = effective.RequestedEndUtc,
                    AvailabilityToleranceMinutes = effective.AvailabilityToleranceMinutes,
                    Budget = effective.Budget,
                    MinRating = effective.MinRating,
                    MinExperienceYears = effective.MinExperienceYears,
                    TopK = remaining
                };

                var nearMissRanked = _ranker.Search(nearMissQuery, nearMissResults.Values.Select(v => v.Provider));
                foreach (var match in nearMissRanked.Results)
                {
                    if (!nearMissResults.TryGetValue(match.ProviderId, out var info))
                        continue;

                    var labels = applied is null
                        ? new List<string>()
                        : RelaxedLabels(snapshot, original, applied, match);

                    if (!string.IsNullOrEmpty(info.Tolerance.Reason))
                        match.ScoreExplanations.Insert(0, info.Tolerance.Reason);

                    if (labels.Count > 0)
                        match.ScoreExplanations.InsertRange(0, labels);

                    hits.Add(new SearchHit(
                        match,
                        labels,
                        IsNearMissAvailability: true,
                        AvailabilityOffsetMinutes: info.Tolerance.OffsetMinutes,
                        AvailabilityNote: info.Tolerance.Reason));
                }
            }
        }

        var independent = _computeIndependentCounts
            ? CountIndependently(snapshot, effective, stages.CategoryIds)
            : new List<IndependentCount>();

        var diagnosis = SearchDiagnoser.Diagnose(effective, stages.Funnel, independent, hits.Count);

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

    private Dictionary<int, (Provider Provider, AvailabilityToleranceResult Tolerance)> FindNearMissAvailabilityCandidates(
        SearchSnapshot snapshot,
        SearchQuery query,
        DateTime startUtc,
        DateTime endUtc,
        ITolerantAvailabilityChecker tolerant,
        HashSet<int> excludeIds)
    {
        var categoryIds = snapshot.ServiceIndex.GetCandidates(query.CategoryId, new HashSet<int>());
        var ids = query.RequiredSkillIds.Count > 0
            ? snapshot.ServiceIndex.GetCandidates(query.CategoryId, query.RequiredSkillIds)
            : categoryIds;

        var candidates = FindLocated(snapshot, query, ids)
            .Where(p => !excludeIds.Contains(p.Id));

        foreach (var constraint in _filterOrder)
        {
            if (constraint == SearchConstraint.Availability)
                continue;
            var filter = BuildFilter(constraint, query);
            if (filter is not null)
                candidates = candidates.Where(filter);
        }

        var matches = new Dictionary<int, (Provider Provider, AvailabilityToleranceResult Tolerance)>();
        foreach (var provider in candidates)
        {
            var check = tolerant.CheckAvailabilityWithTolerance(
                provider, startUtc, endUtc, query.AvailabilityToleranceMinutes);
            if (check.IsNearMiss)
                matches[provider.Id] = (provider, check);
        }

        return matches;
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

    private static List<string> RelaxedLabels(
        SearchSnapshot snapshot, SearchQuery original, SearchOverrides applied, ProviderMatch match)
    {
        var labels = new List<string>();

        if (!snapshot.Providers.TryGetValue(match.ProviderId, out var provider))
        {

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

        // Deliberately compares against raw provider.RatingAvg (not Bayesian-smoothed rating)
        // so displayed stars, filter expectations, and relaxation messages stay consistent.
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

    private StageResult RunStages(SearchSnapshot snapshot, SearchQuery query)
    {
        var funnel = new List<StageCount>();

        var categoryIds = snapshot.ServiceIndex.GetCandidates(query.CategoryId, new HashSet<int>());
        funnel.Add(new StageCount(nameof(SearchConstraint.Category), categoryIds.Count));

        var ids = categoryIds;
        if (query.RequiredSkillIds.Count > 0)
        {
            ids = snapshot.ServiceIndex.GetCandidates(query.CategoryId, query.RequiredSkillIds);
            funnel.Add(new StageCount(nameof(SearchConstraint.Skills), ids.Count));
        }

        var located = FindLocated(snapshot, query, ids);
        funnel.Add(new StageCount(nameof(SearchConstraint.Location), located.Count));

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

    private int CountMatches(SearchSnapshot snapshot, SearchQuery query) =>
        RunStages(snapshot, query).Survivors.Count;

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

        counts.Add(new(SearchConstraint.Location, FindLocated(snapshot, query, categoryIds).Count));

        var categoryProviders = new List<Provider>();
        foreach (var id in categoryIds)
        {
            if (snapshot.Providers.TryGetValue(id, out var provider))
                categoryProviders.Add(provider);
        }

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

        var nearby = snapshot.SpatialIndex.QueryRadius(
            query.CustomerLatitude, query.CustomerLongitude, query.SearchRadiusKm);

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

            }
        }

        return result;
    }

    private Func<Provider, bool>? BuildFilter(SearchConstraint constraint, SearchQuery query)
    {
        switch (constraint)
        {
            case SearchConstraint.Availability:
                if (query.RequestedStartUtc is { } start && query.RequestedEndUtc is { } end)
                    return provider => _availability.IsAvailable(provider, start, end);
                return null;

            case SearchConstraint.MinRating:
                // Design decision: filter strictly on raw provider.RatingAvg rather than Bayesian-smoothed
                // rating used by ScoreCalculator. An unrated provider (RatingAvg=0, ReviewCount=0) has a
                // Bayesian prior of GlobalMeanRating (4.0) and must NOT falsely pass a MinRating >= 4.0 filter.
                // Customers match the filter against displayed star ratings; ranking still applies Bayesian smoothing.
                if (query.MinRating is { } minRating)
                    return provider => provider.RatingAvg >= minRating;
                return null;

            case SearchConstraint.MinExperience:

                if (query.MinExperienceYears is { } minYears)
                    return provider => (provider.ClaimedExperienceYears ?? 0) >= minYears;
                return null;

            case SearchConstraint.Budget:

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
