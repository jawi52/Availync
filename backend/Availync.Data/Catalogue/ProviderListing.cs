namespace Availync.Data.Catalogue;

public sealed record ProviderListing(
    int Id,
    int CategoryId,
    string Title,
    string? Description,
    string PriceModel,
    decimal? PriceAmount,
    bool IsActive,
    IReadOnlyList<CatalogueName> Skills);
