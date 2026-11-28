namespace Availync.Data.Reviews;

public sealed class ReviewNotFoundException(string message)
    : Exception(message);

public sealed class ReviewRuleException(string message)
    : Exception(message);

public sealed class ReviewAlreadyExistsException(
    string message,
    Exception? inner = null)
    : Exception(message, inner);

public sealed record CreateReviewCommand(
    int JobId,
    int CustomerUserId,
    int Rating,
    string? Comment);

public sealed record ReviewCreatedResult(
    int ReviewId,
    int ProviderUserId);

public sealed record ProviderReviewDto(
    int ReviewId,
    int JobId,
    int ProviderUserId,
    int CustomerUserId,
    string CustomerName,
    byte Rating,
    string? Comment,
    DateTime CreatedAtUtc);

public sealed record ReviewVisibilityResult(
    int ReviewId,
    int ProviderUserId,
    string Visibility);

public sealed record PagedReviewsResult(
    IReadOnlyList<ProviderReviewDto> Items,
    int TotalCount,
    int Page,
    int PageSize);
public sealed record AdminReviewDto(
    int ReviewId,
    int JobId,
    int ProviderUserId,
    string ProviderName,
    int CustomerUserId,
    string CustomerName,
    byte Rating,
    string? Comment,
    string Visibility,
    DateTime CreatedAtUtc);

public sealed record PagedAdminReviewsResult(
    IReadOnlyList<AdminReviewDto> Items,
    int TotalCount,
    int Page,
    int PageSize);
