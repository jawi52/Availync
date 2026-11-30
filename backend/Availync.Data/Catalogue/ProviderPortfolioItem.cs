namespace Availync.Data.Catalogue;

public sealed record ProviderPortfolioItem(
    int Id,
    string Title,
    string? Description,
    string MediaUrl,
    DateTime CreatedAtUtc,
    string VerificationLabel);
