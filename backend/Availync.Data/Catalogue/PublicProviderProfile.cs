namespace Availync.Data.Catalogue;

public sealed record PublicProviderProfile(
    int ProviderId,
    string DisplayName,
    string? Bio,
    int? ClaimedExperienceYears,
    int? AreaId,
    string? AreaName,
    string? AddressText,
    decimal Latitude,
    decimal Longitude,
    decimal ServiceRadiusKm,
    decimal? RatingAverage,
    int ReviewCount,
    int CompletedJobs,
    IReadOnlyList<PublicProviderListing> Listings,
    IReadOnlyList<ProviderPortfolioItem> Portfolio);

public sealed record PublicProviderListing(
    int Id,
    int CategoryId,
    string CategoryName,
    string Title,
    string? Description,
    string PriceModel,
    decimal? PriceAmount,
    IReadOnlyList<CatalogueName> Skills);
