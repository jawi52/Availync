namespace Availync.Data.Catalogue;

public sealed record ProviderProfileWriteModel(
    string? Bio,
    int? ClaimedExperienceYears,
    int? AreaId,
    string? AddressText,
    decimal? Latitude,
    decimal? Longitude,
    decimal ServiceRadiusKm);
