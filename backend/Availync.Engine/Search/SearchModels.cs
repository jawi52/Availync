using Availync.Core.Models;

namespace Availync.Engine.Search;

public enum SearchConstraint
{
    Category,
    Skills,
    Location,
    Availability,
    MinRating,
    MinExperience,
    Budget
}

public enum RelaxationKind { Radius, MinRating, Budget, TimeWindow }

public sealed record SearchOverrides(
    double? SearchRadiusKm = null,
    double? MinRating = null,
    decimal? Budget = null)
{
    public bool IsEmpty => SearchRadiusKm is null && MinRating is null && Budget is null;
}

public sealed record RelaxationSuggestion(
    RelaxationKind Kind,
    string Description,
    int ProviderCount,
    SearchOverrides? Overrides)
{
    public bool IsApplicable => Overrides is not null;
}

public sealed record IndependentCount(SearchConstraint Constraint, int PassingAlone);

public sealed record SearchDiagnosis(
    IReadOnlyList<SearchConstraint> LimitingConstraints,
    string Explanation);

public sealed record SearchHit(
    ProviderMatch Match,
    IReadOnlyList<string> RelaxedRequirements,
    bool IsNearMissAvailability = false,
    int? AvailabilityOffsetMinutes = null,
    string? AvailabilityNote = null)
{
    public bool IsRelaxed => RelaxedRequirements.Count > 0;
}

public sealed record SearchOutcome
{
    public IReadOnlyList<string> ValidationErrors { get; init; } = Array.Empty<string>();
    public IReadOnlyList<SearchHit> Hits { get; init; } = Array.Empty<SearchHit>();

    public IReadOnlyList<StageCount> Funnel { get; init; } = Array.Empty<StageCount>();

    public IReadOnlyList<IndependentCount> IndependentCounts { get; init; } = Array.Empty<IndependentCount>();

    public SearchDiagnosis? Diagnosis { get; init; }
    public IReadOnlyList<RelaxationSuggestion> Suggestions { get; init; } = Array.Empty<RelaxationSuggestion>();

    public SearchOverrides? AppliedOverrides { get; init; }

    public bool IsValid => ValidationErrors.Count == 0;
    public bool IsRelaxedSearch => AppliedOverrides is { IsEmpty: false };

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
