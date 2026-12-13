namespace Availync.Api.Contracts;

public sealed class ProviderListingRequest
{
    public int CategoryId { get; init; }

    public string Title { get; init; } = "";

    public string? Description { get; init; }

    public string PriceModel { get; init; } = "";

    public decimal? PriceAmount { get; init; }

    // Backward-compatible aliases accepted from older clients
    public string? PricingType { get; init; }

    public decimal? BasePrice { get; init; }

    public bool IsActive { get; init; } = true;

    public List<int> SkillIds { get; init; } = [];
}
