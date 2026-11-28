using Availync.Core.Models;

namespace Availync.Engine.TeamBuilder;

/// <summary>
/// One provider listing for one required category. Hourly prices are estimated
/// as one hour because the first version has no job-duration input.
/// </summary>
public sealed record TeamListing(
    int CategoryId,
    PricingModel PriceModel,
    decimal? PriceAmount);

/// <summary>
/// Candidate lists are supplied by the caller; the Engine does not query a database or index.
/// </summary>
public sealed record TeamProviderCandidate(
    int ProviderId,
    IReadOnlyList<TeamListing> Listings);

public sealed record TeamBuilderInput(
    IReadOnlyCollection<int> RequiredCategoryIds,
    IReadOnlyCollection<TeamProviderCandidate> Candidates);

public sealed record TeamCategoryAssignment(
    int CategoryId,
    decimal EstimatedListingCost,
    PricingModel PriceModel);

public sealed record SelectedTeamProvider(
    int ProviderId,
    decimal EstimatedPackageCost,
    IReadOnlyList<TeamCategoryAssignment> Covers);

public sealed record UncoveredTeamCategory(
    int CategoryId,
    string Reason);

public sealed record TeamBuilderResult(
    IReadOnlyList<SelectedTeamProvider> Team,
    IReadOnlyList<UncoveredTeamCategory> Uncovered,
    decimal TotalEstimatedCost,
    string Explanation);
