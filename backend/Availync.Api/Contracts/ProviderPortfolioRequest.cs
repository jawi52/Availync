namespace Availync.Api.Contracts;

public sealed class ProviderPortfolioRequest
{
    public string Title { get; init; } = "";

    public string? Description { get; init; }

    public string MediaUrl { get; init; } = "";
}
