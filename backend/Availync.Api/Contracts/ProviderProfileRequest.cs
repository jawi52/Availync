namespace Availync.Api.Contracts;

public sealed class ProviderProfileRequest
{
    public string? Bio { get; init; }
    public int? ClaimedExperienceYears { get; init; }

    public int? AreaId { get; init; }
    public string? AddressText { get; init; }

    public decimal? Latitude { get; init; }
    public decimal? Longitude { get; init; }

    public decimal ServiceRadiusKm { get; init; }
}
