using System.Data;
using Availync.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Availync.Data.Reviews;

public sealed class ReviewsRepository(
    ISqlConnectionFactory connectionFactory) : IReviewsRepository
{
    public async Task<ReviewCreatedResult> CreateAsync(
        CreateReviewCommand command,
        CancellationToken ct = default)
    {
        if (command.Rating is < 1 or > 5)
        {
            throw new ReviewRuleException(
                "Rating must be between 1 and 5.");
        }

        await using var connection = connectionFactory.Create();
        await connection.OpenAsync(ct);

        await using var transaction =
            (SqlTransaction)await connection.BeginTransactionAsync(
                IsolationLevel.Serializable,
                ct);

        const string ownershipSql = @"
SELECT
    j.status AS JobStatus,
    r.customer_user_id AS CustomerUserId,
    ps.provider_user_id AS ProviderUserId
FROM Jobs j WITH (UPDLOCK, HOLDLOCK)
INNER JOIN ServiceRequests r
    ON r.request_id = j.request_id
INNER JOIN ProviderServices ps
    ON ps.provider_service_id = r.provider_service_id
WHERE j.job_id = @JobId;";

        var job = await connection.QuerySingleOrDefaultAsync<JobReviewContext>(
            new CommandDefinition(
                ownershipSql,
                new { command.JobId },
                transaction,
                cancellationToken: ct));

        if (job is null)
        {
            throw new ReviewNotFoundException(
                $"Job #{command.JobId} was not found.");
        }

        if (job.CustomerUserId != command.CustomerUserId)
        {
            throw new UnauthorizedAccessException(
                "Only the customer who booked this job may review it.");
        }

        if (!string.Equals(
                job.JobStatus,
                "Completed",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new ReviewRuleException(
                "Only completed jobs can be reviewed.");
        }

        const string insertSql = @"
INSERT INTO Reviews
(
    job_id,
    rating,
    comment,
    visibility,
    created_at
)
VALUES
(
    @JobId,
    @Rating,
    @Comment,
    'Visible',
    SYSUTCDATETIME()
);

SELECT CAST(SCOPE_IDENTITY() AS INT);";

        try
        {
            int reviewId = await connection.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    insertSql,
                    new
                    {
                        command.JobId,
                        command.Rating,
                        Comment = string.IsNullOrWhiteSpace(command.Comment)
                            ? null
                            : command.Comment.Trim()
                    },
                    transaction,
                    cancellationToken: ct));

            await transaction.CommitAsync(ct);

            return new ReviewCreatedResult(
                reviewId,
                job.ProviderUserId);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            await transaction.RollbackAsync(ct);

            throw new ReviewAlreadyExistsException(
                "This completed job has already been reviewed.",
                ex);
        }
    }

    public async Task<PagedReviewsResult> GetProviderReviewsAsync(
        int providerUserId,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        int offset = (page - 1) * pageSize;

        const string sql = @"
SELECT COUNT(*)
FROM Reviews rv
INNER JOIN Jobs j
    ON j.job_id = rv.job_id
INNER JOIN ServiceRequests r
    ON r.request_id = j.request_id
INNER JOIN ProviderServices ps
    ON ps.provider_service_id = r.provider_service_id
WHERE ps.provider_user_id = @ProviderUserId
  AND rv.visibility = 'Visible';

SELECT
    rv.review_id AS ReviewId,
    rv.job_id AS JobId,
    ps.provider_user_id AS ProviderUserId,
    r.customer_user_id AS CustomerUserId,
    customer.DisplayName AS CustomerName,
    rv.rating AS Rating,
    rv.comment AS Comment,
    rv.created_at AS CreatedAtUtc
FROM Reviews rv
INNER JOIN Jobs j
    ON j.job_id = rv.job_id
INNER JOIN ServiceRequests r
    ON r.request_id = j.request_id
INNER JOIN ProviderServices ps
    ON ps.provider_service_id = r.provider_service_id
INNER JOIN AspNetUsers customer
    ON customer.Id = r.customer_user_id
WHERE ps.provider_user_id = @ProviderUserId
  AND rv.visibility = 'Visible'
ORDER BY rv.created_at DESC, rv.review_id DESC
OFFSET @Offset ROWS
FETCH NEXT @PageSize ROWS ONLY;";

        await using var connection = connectionFactory.Create();
        await connection.OpenAsync(ct);

        using var multi = await connection.QueryMultipleAsync(
            new CommandDefinition(
                sql,
                new
                {
                    ProviderUserId = providerUserId,
                    Offset = offset,
                    PageSize = pageSize
                },
                cancellationToken: ct));

        int totalCount = await multi.ReadSingleAsync<int>();

        var items = (await multi.ReadAsync<ProviderReviewDto>())
            .ToList();

        return new PagedReviewsResult(
            items,
            totalCount,
            page,
            pageSize);
    }

    public async Task<PagedAdminReviewsResult> GetAdminReviewsAsync(
        string? visibility = null,
        string? search = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, 1_000_000);
        pageSize = Math.Clamp(pageSize, 1, 100);

        string? normalizedSearch =
            string.IsNullOrWhiteSpace(search) ? null : search.Trim();

        long offset = ((long)page - 1) * pageSize;

        const string sql = """
            SELECT COUNT(*)
            FROM dbo.Reviews rv
            INNER JOIN dbo.Jobs j
                ON j.job_id = rv.job_id
            INNER JOIN dbo.ServiceRequests r
                ON r.request_id = j.request_id
            INNER JOIN dbo.ProviderServices ps
                ON ps.provider_service_id = r.provider_service_id
            INNER JOIN dbo.AspNetUsers customer
                ON customer.Id = r.customer_user_id
            INNER JOIN dbo.AspNetUsers provider
                ON provider.Id = ps.provider_user_id
            WHERE (@Visibility IS NULL OR rv.visibility = @Visibility)
              AND
              (
                  @SearchPattern IS NULL
                  OR customer.DisplayName LIKE @SearchPattern
                  OR provider.DisplayName LIKE @SearchPattern
                  OR rv.comment LIKE @SearchPattern
              );

            SELECT
                rv.review_id AS ReviewId,
                rv.job_id AS JobId,
                ps.provider_user_id AS ProviderUserId,
                provider.DisplayName AS ProviderName,
                r.customer_user_id AS CustomerUserId,
                customer.DisplayName AS CustomerName,
                rv.rating AS Rating,
                rv.comment AS Comment,
                rv.visibility AS Visibility,
                rv.created_at AS CreatedAtUtc
            FROM dbo.Reviews rv
            INNER JOIN dbo.Jobs j
                ON j.job_id = rv.job_id
            INNER JOIN dbo.ServiceRequests r
                ON r.request_id = j.request_id
            INNER JOIN dbo.ProviderServices ps
                ON ps.provider_service_id = r.provider_service_id
            INNER JOIN dbo.AspNetUsers customer
                ON customer.Id = r.customer_user_id
            INNER JOIN dbo.AspNetUsers provider
                ON provider.Id = ps.provider_user_id
            WHERE (@Visibility IS NULL OR rv.visibility = @Visibility)
              AND
              (
                  @SearchPattern IS NULL
                  OR customer.DisplayName LIKE @SearchPattern
                  OR provider.DisplayName LIKE @SearchPattern
                  OR rv.comment LIKE @SearchPattern
              )
            ORDER BY rv.created_at DESC, rv.review_id DESC
            OFFSET @Offset ROWS
            FETCH NEXT @PageSize ROWS ONLY;
            """;

        await using var connection = connectionFactory.Create();
        await connection.OpenAsync(ct);

        using var multi = await connection.QueryMultipleAsync(
            new CommandDefinition(
                sql,
                new
                {
                    Visibility = visibility,
                    SearchPattern = normalizedSearch is null
                        ? null
                        : $"%{normalizedSearch}%",
                    Offset = offset,
                    PageSize = pageSize
                },
                cancellationToken: ct));

        int totalCount = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<AdminReviewDto>()).ToList();

        return new PagedAdminReviewsResult(
            items,
            totalCount,
            page,
            pageSize);
    }

    public async Task<ReviewVisibilityResult?> SetVisibilityAsync(
        int reviewId,
        bool visible,
        CancellationToken ct = default)
    {
        const string sql = @"
UPDATE rv
SET visibility = @Visibility
OUTPUT
    inserted.review_id AS ReviewId,
    ps.provider_user_id AS ProviderUserId,
    inserted.visibility AS Visibility
FROM Reviews rv
INNER JOIN Jobs j
    ON j.job_id = rv.job_id
INNER JOIN ServiceRequests r
    ON r.request_id = j.request_id
INNER JOIN ProviderServices ps
    ON ps.provider_service_id = r.provider_service_id
WHERE rv.review_id = @ReviewId;";

        await using var connection = connectionFactory.Create();
        await connection.OpenAsync(ct);

        return await connection.QuerySingleOrDefaultAsync<
            ReviewVisibilityResult>(
            new CommandDefinition(
                sql,
                new
                {
                    ReviewId = reviewId,
                    Visibility = visible ? "Visible" : "Hidden"
                },
                cancellationToken: ct));
    }

    private sealed record JobReviewContext(
        string JobStatus,
        int CustomerUserId,
        int ProviderUserId);
}
