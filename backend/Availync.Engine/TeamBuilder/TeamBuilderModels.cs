using Availync.Core.Models;

namespace Availync.Engine.TeamBuilder;

public sealed record TeamListing(
    int CategoryId,
    PricingModel PriceModel,
    decimal? PriceAmount);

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
