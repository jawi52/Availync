namespace Availync.Data.Catalogue;

public sealed record ProviderListingWriteModel(
    int CategoryId,
    string Title,
    string? Description,
    string PriceModel,
    decimal? PriceAmount,
    bool IsActive,
    IReadOnlyList<int> SkillIds);
