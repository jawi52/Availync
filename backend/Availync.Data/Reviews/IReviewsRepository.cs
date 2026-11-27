namespace Availync.Data.Reviews;

public interface IReviewsRepository
{
    Task<ReviewCreatedResult> CreateAsync(
        CreateReviewCommand command,
        CancellationToken ct = default);

    Task<PagedReviewsResult> GetProviderReviewsAsync(
        int providerUserId,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default);

    Task<ReviewVisibilityResult?> SetVisibilityAsync(
        int reviewId,
        bool visible,
        CancellationToken ct = default);
}