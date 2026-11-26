using Availync.Core.Models;

namespace Availync.Engine.Search;

/// <summary>The constraints a search can fail on. Used by the counters, the diagnosis and the funnel.</summary>
public enum SearchConstraint
{
    Category,
    Skills,
    Location,      // exact check: inside the customer's radius AND the provider's own radius
    Availability,
    MinRating,
    MinExperience,
    Budget
}

/// <summary>Which requirement a relaxation suggestion would loosen.</summary>
public enum RelaxationKind { Radius, MinRating, Budget, TimeWindow }

/// <summary>
/// Changes the customer has ACCEPTED. A null field means "keep the original value".
/// The original SearchQuery is never modified: the pipeline reads these on top of it.
/// </summary>
public sealed record SearchOverrides(
    double? SearchRadiusKm = null,
    double? MinRating = null,
    decimal? Budget = null)
{
    public bool IsEmpty => SearchRadiusKm is null && MinRating is null && Budget is null;
}

/// <summary>
/// One idea for loosening the search, with how many providers it would give.
/// Overrides is null for TimeWindow: that one is advice only and cannot be applied automatically.
/// </summary>
public sealed record RelaxationSuggestion(
    RelaxationKind Kind,
    string Description,
    int ProviderCount,
    SearchOverrides? Overrides)
{
    public bool IsApplicable => Overrides is not null;
}

/// <summary>How many category candidates pass ONE constraint on its own (not cumulative).</summary>
public sealed record IndependentCount(SearchConstraint Constraint, int PassingAlone);

/// <summary>Why a search returned nothing: the limiting constraint(s) and a plain explanation.</summary>
public sealed record SearchDiagnosis(
    IReadOnlyList<SearchConstraint> LimitingConstraints,
    string Explanation);

/// <summary>
/// One result plus the requirements that were relaxed to get it.
/// An exact match has an empty RelaxedRequirements list, so a relaxed result can never look exact.
/// </summary>
public sealed record SearchHit(ProviderMatch Match, IReadOnlyList<string> RelaxedRequirements)
{
    public bool IsRelaxed => RelaxedRequirements.Count > 0;
}

/// <summary>Everything one search returns. Immutable once built.</summary>
public sealed record SearchOutcome
{
    public IReadOnlyList<string> ValidationErrors { get; init; } = Array.Empty<string>();
    public IReadOnlyList<SearchHit> Hits { get; init; } = Array.Empty<SearchHit>();

    /// <summary>Cumulative funnel: the count after each stage, in pipeline order.</summary>
    public IReadOnlyList<StageCount> Funnel { get; init; } = Array.Empty<StageCount>();

    /// <summary>Independent counts: each constraint tested alone against the category candidates.</summary>
    public IReadOnlyList<IndependentCount> IndependentCounts { get; init; } = Array.Empty<IndependentCount>();

    public SearchDiagnosis? Diagnosis { get; init; }
    public IReadOnlyList<RelaxationSuggestion> Suggestions { get; init; } = Array.Empty<RelaxationSuggestion>();

    /// <summary>The overrides this search ran with, or null for an exact search.</summary>
    public SearchOverrides? AppliedOverrides { get; init; }

    public bool IsValid => ValidationErrors.Count == 0;
    public bool IsRelaxedSearch => AppliedOverrides is { IsEmpty: false };

    /// <summary>
    /// Converts to the Core response for callers that only know SearchResponse.
    /// Relaxed labels cannot be carried by that type, so use Hits when labels matter.
    /// </summary>
    public SearchResponse ToSearchResponse()
    {
        var notes = new List<string>(ValidationErrors);
        if (Diagnosis is not null) notes.Add(Diagnosis.Explanation);

        return new SearchResponse
        {
            Results = Hits.Select(h => h.Match).ToList(),
            StageCounts = Funnel.ToList(),
            FailureDiagnoses = notes
        };
    }
}