
namespace Availync.Data.Catalogue;

public sealed class ProviderProfileDetails
{
    public int ProviderUserId { get; set; }

    public string ProfileStatus { get; set; } = string.Empty;

    public string? Bio { get; set; }

    public int? ClaimedExperienceYears { get; set; }

    public int? AreaId { get; set; }

    public string? AreaName { get; set; }

    public string? AddressText { get; set; }

    public decimal Latitude { get; set; }

    public decimal Longitude { get; set; }

    public decimal ServiceRadiusKm { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}
