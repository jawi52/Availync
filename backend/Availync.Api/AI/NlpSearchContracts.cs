using Availync.Core.Models;
using Availync.Engine.Search;

namespace Availync.Api.AI;

public enum NlpSearchIntent
{
    FIND_PROVIDER,
    FIND_SERVICE,
    MODIFY_SEARCH,
    CHECK_AVAILABILITY,
    COMPARE_PROVIDERS,
    VIEW_PROVIDER_DETAILS,
    UNKNOWN
}

public sealed record NlpSearchRequest(
    string Query,
    int? DefaultCategoryId = null,
    string? DefaultCity = null,
    string? DefaultArea = null,
    double? CustomerLatitude = null,
    double? CustomerLongitude = null,
    bool ExecuteSearch = true,
    string? RequestId = null,
    string? AccountKey = null);

public sealed record ExtractedBudgetDto(
    decimal? Maximum,
    string Currency = "PKR");

public sealed record ExtractedSearchParamsDto(
    NlpSearchIntent Intent,
    int? CategoryId,
    string? CategoryName,
    IReadOnlyList<int> SkillIds,
    IReadOnlyList<string> SkillNames,
    string? LocationText,
    string? CityName,
    string? AreaName,
    double? Latitude,
    double? Longitude,
    double SearchRadiusKm,
    ExtractedBudgetDto? Budget,
    string? RequestedDate,
    string? RequestedTime,
    DateTime? RequestedStartUtc,
    DateTime? RequestedEndUtc,
    double? MinRating,
    double Confidence,
    bool NeedsClarification,
    string? ClarificationQuestion,
    IReadOnlyList<string> UnresolvedEntities,
    int? MinExperienceYears = null);

public sealed record NlpSearchResponse(
    string OriginalQuery,
    string NormalizedQuery,
    ExtractedSearchParamsDto Extracted,
    string ResolutionMode,
    string? ProviderUsed,
    string? ModelUsed,
    bool FallbackUsed,
    string? FallbackReason,
    bool SearchExecuted,
    SearchQuery? ExecutedSearchQuery,
    object? SearchResponse);

public sealed class LlmNlpExtractionDto
{
    public string? Intent { get; set; }
    public string? Category { get; set; }
    public List<string>? Skills { get; set; }
    public string? Location { get; set; }
    public double? RadiusKm { get; set; }
    public decimal? MaxBudgetPkr { get; set; }
    public string? RequestedDate { get; set; }
    public string? RequestedTime { get; set; }
    public double? MinRating { get; set; }
    public double? Confidence { get; set; }
    public bool? NeedsClarification { get; set; }
    public string? ClarificationQuestion { get; set; }
}
