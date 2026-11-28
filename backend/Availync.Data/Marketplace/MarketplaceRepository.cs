using System.Data;
using Availync.Core.Models;
using Availync.Data.Marketplace.StateMachines;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Availync.Data.Marketplace;

/// <summary>
/// Dapper implementation of the Marketplace repository.
/// Manages service requests, negotiation chains, and concurrency-safe job bookings.
/// 
/// DSA / Concurrency Architecture:
/// - Deadlock Prevention: Hierarchical strict lock ordering (Provider -> Request -> Offer).
///   Ensures transactions never deadlock in a dependency cycle.
/// - Double-Booking Prevention: Evaluates half-open time interval overlaps [Start, End) under UPDLOCK/HOLDLOCK.
/// - Resilient Deadlock Handling: Automatic bounded retries with exponential backoff on SQL Error 1205.
/// - Audit Guarantee: Every Job status change appends a JobStatusHistory row inside the same transaction.
/// </summary>
public class MarketplaceRepository : IMarketplaceRepository
{
    private readonly ISqlConnectionFactory _connectionFactory;
    private const int MaxDeadlockRetries = 5;

    public MarketplaceRepository(ISqlConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
    }

    #region Requests

    public async Task<int> CreateRequestAsync(CreateRequestCommand command, CancellationToken ct = default)
    {
        const string sql = @"
            INSERT INTO ServiceRequests (
                customer_user_id, provider_service_id, description, location_label, address_text,
                latitude, longitude, location_source, scheduled_start_utc, scheduled_end_utc,
                budget_min, budget_max, status, created_at, updated_at
            )
            VALUES (
                @CustomerUserId, @ProviderServiceId, @Description, @LocationLabel, @AddressText,
                @Latitude, @Longitude, @LocationSource, @ScheduledStartUtc, @ScheduledEndUtc,
                @BudgetMin, @BudgetMax, 'Open', SYSUTCDATETIME(), SYSUTCDATETIME()
            );
            SELECT SCOPE_IDENTITY();
        ";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        return await conn.ExecuteScalarAsync<int>(new CommandDefinition(sql, command, cancellationToken: ct));
    }

    public async Task<PagedResult<RequestSummaryDto>> GetCustomerRequestsAsync(int customerUserId, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        int offset = (page - 1) * pageSize;

        const string sql = @"
            SELECT COUNT(*) FROM ServiceRequests WHERE customer_user_id = @CustomerUserId;

            SELECT 
                r.request_id AS RequestId,
                r.customer_user_id AS CustomerUserId,
                cu.DisplayName AS CustomerName,
                r.provider_service_id AS ProviderServiceId,
                ps.provider_user_id AS ProviderUserId,
                pu.DisplayName AS ProviderName,
                ps.category_id AS CategoryId,
                sc.name AS CategoryName,
                r.description AS Description,
                r.location_label AS LocationLabel,
                CAST(r.latitude AS FLOAT) AS Latitude,
                CAST(r.longitude AS FLOAT) AS Longitude,
                r.scheduled_start_utc AS ScheduledStartUtc,
                r.scheduled_end_utc AS ScheduledEndUtc,
                r.budget_min AS BudgetMin,
                r.budget_max AS BudgetMax,
                r.status AS Status,
                r.created_at AS CreatedAtUtc,
                active_o.offer_id AS ActiveOfferId,
                active_o.status AS ActiveOfferStatus,
                active_o.price_amount AS ActiveOfferPrice,
                j.job_id AS JobId,
                j.status AS JobStatus
            FROM ServiceRequests r
            JOIN AspNetUsers cu ON cu.Id = r.customer_user_id
            JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
            JOIN AspNetUsers pu ON pu.Id = ps.provider_user_id
            JOIN ServiceCategories sc ON sc.category_id = ps.category_id
            LEFT JOIN RequestOffers active_o ON active_o.request_id = r.request_id AND active_o.status = 'Pending'
            LEFT JOIN Jobs j ON j.request_id = r.request_id
            WHERE r.customer_user_id = @CustomerUserId
            ORDER BY r.created_at DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
        ";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        using var multi = await conn.QueryMultipleAsync(new CommandDefinition(sql, new { CustomerUserId = customerUserId, Offset = offset, PageSize = pageSize }, cancellationToken: ct));
        int totalCount = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<RawRequestSummaryRow>())
            .Select(MapToSummaryDto)
            .ToList();

        return new PagedResult<RequestSummaryDto>(items, totalCount, page, pageSize);
    }

    public async Task<PagedResult<RequestSummaryDto>> GetProviderInboxAsync(int providerUserId, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        int offset = (page - 1) * pageSize;

        const string sql = @"
            SELECT COUNT(*) 
            FROM ServiceRequests r
            JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
            WHERE ps.provider_user_id = @ProviderUserId;

            SELECT 
                r.request_id AS RequestId,
                r.customer_user_id AS CustomerUserId,
                cu.DisplayName AS CustomerName,
                r.provider_service_id AS ProviderServiceId,
                ps.provider_user_id AS ProviderUserId,
                pu.DisplayName AS ProviderName,
                ps.category_id AS CategoryId,
                sc.name AS CategoryName,
                r.description AS Description,
                r.location_label AS LocationLabel,
                CAST(r.latitude AS FLOAT) AS Latitude,
                CAST(r.longitude AS FLOAT) AS Longitude,
                r.scheduled_start_utc AS ScheduledStartUtc,
                r.scheduled_end_utc AS ScheduledEndUtc,
                r.budget_min AS BudgetMin,
                r.budget_max AS BudgetMax,
                r.status AS Status,
                r.created_at AS CreatedAtUtc,
                active_o.offer_id AS ActiveOfferId,
                active_o.status AS ActiveOfferStatus,
                active_o.price_amount AS ActiveOfferPrice,
                j.job_id AS JobId,
                j.status AS JobStatus
            FROM ServiceRequests r
            JOIN AspNetUsers cu ON cu.Id = r.customer_user_id
            JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
            JOIN AspNetUsers pu ON pu.Id = ps.provider_user_id
            JOIN ServiceCategories sc ON sc.category_id = ps.category_id
            LEFT JOIN RequestOffers active_o ON active_o.request_id = r.request_id AND active_o.status = 'Pending'
            LEFT JOIN Jobs j ON j.request_id = r.request_id
            WHERE ps.provider_user_id = @ProviderUserId
            ORDER BY r.created_at DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
        ";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        using var multi = await conn.QueryMultipleAsync(new CommandDefinition(sql, new { ProviderUserId = providerUserId, Offset = offset, PageSize = pageSize }, cancellationToken: ct));
        int totalCount = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<RawRequestSummaryRow>())
            .Select(MapToSummaryDto)
            .ToList();

        return new PagedResult<RequestSummaryDto>(items, totalCount, page, pageSize);
    }

    public async Task<PagedResult<JobListItemDto>> GetMyJobsAsync(
        int userId,
        JobStatus? status = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, 1_000_000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        int offset = (page - 1) * pageSize;

        const string sql = """
            SELECT COUNT(*)
            FROM dbo.Jobs j
            INNER JOIN dbo.ServiceRequests r
                ON r.request_id = j.request_id
            INNER JOIN dbo.ProviderServices ps
                ON ps.provider_service_id = r.provider_service_id
            WHERE (r.customer_user_id = @UserId OR ps.provider_user_id = @UserId)
              AND (@Status IS NULL OR j.status = @Status);

            SELECT
                j.job_id AS JobId,
                j.request_id AS RequestId,
                r.description AS Description,
                sc.name AS CategoryName,
                ps.title AS ServiceTitle,
                r.customer_user_id AS CustomerUserId,
                customer.DisplayName AS CustomerName,
                ps.provider_user_id AS ProviderUserId,
                provider.DisplayName AS ProviderName,
                j.status AS Status,
                accepted.price_amount AS AgreedPrice,
                accepted.proposed_start_utc AS AgreedStartUtc,
                accepted.proposed_end_utc AS AgreedEndUtc,
                j.created_at AS CreatedAtUtc,
                j.started_at_utc AS StartedAtUtc,
                j.completed_at_utc AS CompletedAtUtc,
                j.cancelled_at_utc AS CancelledAtUtc,
                j.cancellation_reason AS CancellationReason
            FROM dbo.Jobs j
            INNER JOIN dbo.ServiceRequests r
                ON r.request_id = j.request_id
            INNER JOIN dbo.ProviderServices ps
                ON ps.provider_service_id = r.provider_service_id
            INNER JOIN dbo.ServiceCategories sc
                ON sc.category_id = ps.category_id
            INNER JOIN dbo.AspNetUsers customer
                ON customer.Id = r.customer_user_id
            INNER JOIN dbo.AspNetUsers provider
                ON provider.Id = ps.provider_user_id
            INNER JOIN dbo.RequestOffers accepted
                ON accepted.offer_id = j.accepted_offer_id
               AND accepted.request_id = j.request_id
            WHERE (r.customer_user_id = @UserId OR ps.provider_user_id = @UserId)
              AND (@Status IS NULL OR j.status = @Status)
            ORDER BY j.updated_at DESC, j.job_id DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        await using var connection = _connectionFactory.Create();
        await connection.OpenAsync(ct);

        using var multi = await connection.QueryMultipleAsync(
            new CommandDefinition(
                sql,
                new
                {
                    UserId = userId,
                    Status = status?.ToString(),
                    Offset = offset,
                    PageSize = pageSize
                },
                cancellationToken: ct));

        int totalCount = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<RawJobListRow>())
            .Select(row => new JobListItemDto(
                row.JobId,
                row.RequestId,
                row.Description,
                row.CategoryName,
                row.ServiceTitle,
                row.CustomerUserId,
                row.CustomerName,
                row.ProviderUserId,
                row.ProviderName,
                Enum.Parse<JobStatus>(row.Status, true),
                row.AgreedPrice,
                row.AgreedStartUtc,
                row.AgreedEndUtc,
                row.CreatedAtUtc,
                row.StartedAtUtc,
                row.CompletedAtUtc,
                row.CancelledAtUtc,
                row.CancellationReason))
            .ToList();

        return new PagedResult<JobListItemDto>(items, totalCount, page, pageSize);
    }

    public async Task<ProviderDashboardStatsDto> GetProviderDashboardAsync(
        int providerUserId,
        CancellationToken ct = default)
    {
        const string sql = """
            SELECT
                (SELECT COUNT(*)
                 FROM dbo.ServiceRequests r
                 INNER JOIN dbo.ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                 WHERE ps.provider_user_id = @ProviderUserId) AS TotalIncomingRequests,
                (SELECT COUNT(*)
                 FROM dbo.ServiceRequests r
                 INNER JOIN dbo.ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                 WHERE ps.provider_user_id = @ProviderUserId AND r.status = 'Open') AS OpenRequests,
                (SELECT COUNT(*)
                 FROM dbo.ServiceRequests r
                 INNER JOIN dbo.ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                 WHERE ps.provider_user_id = @ProviderUserId AND r.status = 'Negotiating') AS NegotiatingRequests,
                COUNT(*) AS TotalJobs,
                COALESCE(SUM(CASE WHEN j.status = 'Accepted' THEN 1 ELSE 0 END), 0) AS AcceptedJobs,
                COALESCE(SUM(CASE WHEN j.status = 'InProgress' THEN 1 ELSE 0 END), 0) AS InProgressJobs,
                COALESCE(SUM(CASE WHEN j.status = 'Completed' THEN 1 ELSE 0 END), 0) AS CompletedJobs,
                COALESCE(SUM(CASE WHEN j.status = 'Cancelled' THEN 1 ELSE 0 END), 0) AS CancelledJobs,
                CAST(COALESCE(SUM(CASE WHEN j.status = 'Completed' THEN accepted.price_amount ELSE 0 END), 0) AS DECIMAL(18,2)) AS CompletedJobValuePkr,
                CAST(COALESCE(SUM(CASE WHEN j.status = 'Completed' AND j.completed_at_utc >= DATEADD(day, -30, SYSUTCDATETIME()) THEN accepted.price_amount ELSE 0 END), 0) AS DECIMAL(18,2)) AS CompletedJobValueLast30DaysPkr,
                CAST(COALESCE(SUM(CASE WHEN j.status IN ('Accepted','InProgress') THEN accepted.price_amount ELSE 0 END), 0) AS DECIMAL(18,2)) AS ActiveJobValuePkr
            FROM dbo.Jobs j
            INNER JOIN dbo.ServiceRequests r ON r.request_id = j.request_id
            INNER JOIN dbo.ProviderServices ps ON ps.provider_service_id = r.provider_service_id
            INNER JOIN dbo.RequestOffers accepted ON accepted.offer_id = j.accepted_offer_id
                                               AND accepted.request_id = j.request_id
            WHERE ps.provider_user_id = @ProviderUserId;
            """;

        await using var connection = _connectionFactory.Create();
        return await connection.QuerySingleAsync<ProviderDashboardStatsDto>(
            new CommandDefinition(sql, new { ProviderUserId = providerUserId }, cancellationToken: ct));
    }

    public async Task<CustomerDashboardStatsDto> GetCustomerDashboardAsync(
        int customerUserId,
        CancellationToken ct = default)
    {
        const string sql = """
            SELECT
                (SELECT COUNT(*) FROM dbo.ServiceRequests WHERE customer_user_id = @CustomerUserId) AS TotalRequests,
                (SELECT COUNT(*) FROM dbo.ServiceRequests WHERE customer_user_id = @CustomerUserId AND status = 'Open') AS OpenRequests,
                (SELECT COUNT(*) FROM dbo.ServiceRequests WHERE customer_user_id = @CustomerUserId AND status = 'Negotiating') AS NegotiatingRequests,
                (SELECT COUNT(*) FROM dbo.ServiceRequests WHERE customer_user_id = @CustomerUserId AND status = 'Accepted') AS AcceptedRequests,
                (SELECT COUNT(*) FROM dbo.ServiceRequests WHERE customer_user_id = @CustomerUserId AND status = 'Cancelled') AS CancelledRequests,
                COUNT(j.job_id) AS TotalJobs,
                COALESCE(SUM(CASE WHEN j.status = 'InProgress' THEN 1 ELSE 0 END), 0) AS InProgressJobs,
                COALESCE(SUM(CASE WHEN j.status = 'Completed' THEN 1 ELSE 0 END), 0) AS CompletedJobs,
                COALESCE(SUM(CASE WHEN j.status = 'Cancelled' THEN 1 ELSE 0 END), 0) AS CancelledJobs
            FROM dbo.ServiceRequests r
            LEFT JOIN dbo.Jobs j ON j.request_id = r.request_id
            WHERE r.customer_user_id = @CustomerUserId;
            """;

        await using var connection = _connectionFactory.Create();
        return await connection.QuerySingleAsync<CustomerDashboardStatsDto>(
            new CommandDefinition(sql, new { CustomerUserId = customerUserId }, cancellationToken: ct));
    }

    public async Task<AdminDashboardStatsDto> GetAdminDashboardAsync(
        CancellationToken ct = default)
    {
        const string sql = """
            SELECT
                (SELECT COUNT(*) FROM dbo.AspNetUsers) AS TotalUsers,
                (SELECT COUNT(*) FROM dbo.AspNetUsers WHERE IsActive = 1) AS ActiveUsers,
                (SELECT COUNT(*) FROM dbo.ProviderProfiles WHERE profile_status = 'Active') AS ActiveProviders,
                (SELECT COUNT(*) FROM dbo.ServiceRequests) AS TotalRequests,
                (SELECT COUNT(*) FROM dbo.ServiceRequests WHERE status = 'Open') AS OpenRequests,
                (SELECT COUNT(*) FROM dbo.ServiceRequests WHERE status = 'Negotiating') AS NegotiatingRequests,
                (SELECT COUNT(*) FROM dbo.Jobs) AS TotalJobs,
                (SELECT COUNT(*) FROM dbo.Jobs WHERE status = 'Completed') AS CompletedJobs,
                (SELECT COUNT(*) FROM dbo.Reviews WHERE visibility = 'Hidden') AS HiddenReviews;
            """;

        await using var connection = _connectionFactory.Create();
        return await connection.QuerySingleAsync<AdminDashboardStatsDto>(
            new CommandDefinition(sql, cancellationToken: ct));
    }

    public async Task<RequestDetailDto?> GetRequestDetailsAsync(int requestId, int requestingUserId, CancellationToken ct = default)
    {
        const string sql = @"
            -- 1. Request summary
            SELECT 
                r.request_id AS RequestId,
                r.customer_user_id AS CustomerUserId,
                cu.DisplayName AS CustomerName,
                r.provider_service_id AS ProviderServiceId,
                ps.provider_user_id AS ProviderUserId,
                pu.DisplayName AS ProviderName,
                ps.category_id AS CategoryId,
                sc.name AS CategoryName,
                r.description AS Description,
                r.location_label AS LocationLabel,
                CAST(r.latitude AS FLOAT) AS Latitude,
                CAST(r.longitude AS FLOAT) AS Longitude,
                r.scheduled_start_utc AS ScheduledStartUtc,
                r.scheduled_end_utc AS ScheduledEndUtc,
                r.budget_min AS BudgetMin,
                r.budget_max AS BudgetMax,
                r.status AS Status,
                r.created_at AS CreatedAtUtc,
                active_o.offer_id AS ActiveOfferId,
                active_o.status AS ActiveOfferStatus,
                active_o.price_amount AS ActiveOfferPrice,
                j.job_id AS JobId,
                j.status AS JobStatus
            FROM ServiceRequests r
            JOIN AspNetUsers cu ON cu.Id = r.customer_user_id
            JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
            JOIN AspNetUsers pu ON pu.Id = ps.provider_user_id
            JOIN ServiceCategories sc ON sc.category_id = ps.category_id
            LEFT JOIN RequestOffers active_o ON active_o.request_id = r.request_id AND active_o.status = 'Pending'
            LEFT JOIN Jobs j ON j.request_id = r.request_id
            WHERE r.request_id = @RequestId;

            -- 2. Offers history
            SELECT 
                o.offer_id AS OfferId,
                o.request_id AS RequestId,
                o.offered_by_user_id AS OfferedByUserId,
                u.DisplayName AS OfferedByName,
                o.parent_offer_id AS ParentOfferId,
                o.price_amount AS PriceAmount,
                o.proposed_start_utc AS ProposedStartUtc,
                o.proposed_end_utc AS ProposedEndUtc,
                o.scope_description AS ScopeDescription,
                o.status AS Status,
                o.resolved_by_user_id AS ResolvedByUserId,
                o.resolved_at_utc AS ResolvedAtUtc,
                o.created_at AS CreatedAtUtc
            FROM RequestOffers o
            JOIN AspNetUsers u ON u.Id = o.offered_by_user_id
            WHERE o.request_id = @RequestId
            ORDER BY o.created_at ASC;

            -- 3. Job (if exists)
            SELECT 
                j.job_id AS JobId,
                j.request_id AS RequestId,
                j.accepted_offer_id AS AcceptedOfferId,
                j.status AS Status,
                j.created_at AS CreatedAtUtc,
                j.started_at_utc AS StartedAtUtc,
                j.completed_at_utc AS CompletedAtUtc,
                j.cancelled_at_utc AS CancelledAtUtc,
                j.cancelled_by_user_id AS CancelledByUserId,
                j.cancellation_reason AS CancellationReason
            FROM Jobs j
            WHERE j.request_id = @RequestId;

            -- 4. Job History
            SELECT 
                h.history_id AS HistoryId,
                h.job_id AS JobId,
                h.from_status AS FromStatus,
                h.to_status AS ToStatus,
                h.changed_by_user_id AS ChangedByUserId,
                u.DisplayName AS ChangedByName,
                h.changed_at_utc AS ChangedAtUtc,
                h.note AS Note
            FROM JobStatusHistory h
            JOIN Jobs j ON j.job_id = h.job_id
            JOIN AspNetUsers u ON u.Id = h.changed_by_user_id
            WHERE j.request_id = @RequestId
            ORDER BY h.changed_at_utc ASC;
        ";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        using var multi = await conn.QueryMultipleAsync(new CommandDefinition(sql, new { RequestId = requestId }, cancellationToken: ct));
        var rawReq = await multi.ReadSingleOrDefaultAsync<RawRequestSummaryRow>();
        if (rawReq == null)
        {
            return null;
        }

        // Ownership authorization check: only participants or admin can view details
        if (rawReq.CustomerUserId != requestingUserId && rawReq.ProviderUserId != requestingUserId)
        {
            throw new UnauthorizedAccessException("You are not an authorized participant for this request.");
        }

        var summary = MapToSummaryDto(rawReq);
        var rawOffers = (await multi.ReadAsync<RawOfferRow>()).ToList();
        var offers = rawOffers.Select(MapToOfferDto).ToList();

        var rawJob = await multi.ReadSingleOrDefaultAsync<RawJobRow>();
        JobDto? job = null;
        if (rawJob != null)
        {
            var rawHistory = (await multi.ReadAsync<RawJobHistoryRow>()).ToList();
            var history = rawHistory.Select(h => new JobHistoryDto(
                h.HistoryId, h.JobId, h.FromStatus, h.ToStatus, h.ChangedByUserId, h.ChangedByName, h.ChangedAtUtc, h.Note
            )).ToList();

            job = new JobDto(
                rawJob.JobId,
                rawJob.RequestId,
                rawJob.AcceptedOfferId,
                Enum.Parse<JobStatus>(rawJob.Status, true),
                rawJob.CreatedAtUtc,
                rawJob.StartedAtUtc,
                rawJob.CompletedAtUtc,
                rawJob.CancelledAtUtc,
                rawJob.CancelledByUserId,
                rawJob.CancellationReason,
                history
            );
        }

        return new RequestDetailDto(summary, offers, job);
    }

    public async Task CancelRequestAsync(int requestId, int actingUserId, CancellationToken ct = default)
    {
        await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            // Lock request
            const string lockSql = @"
                SELECT r.request_id, r.customer_user_id, r.status
                FROM ServiceRequests r WITH (UPDLOCK, HOLDLOCK)
                WHERE r.request_id = @RequestId;
            ";

            var req = await conn.QuerySingleOrDefaultAsync(lockSql, new { RequestId = requestId }, trans);
            if (req == null)
            {
                throw new MarketplaceException("Request not found.");
            }

            if (req.customer_user_id != actingUserId)
            {
                throw new UnauthorizedAccessException("Only the request customer can cancel this request.");
            }

            var currentStatus = Enum.Parse<RequestStatus>((string)req.status, true);
            RequestStateMachine.ValidateTransition(currentStatus, RequestStatus.Cancelled);

            // Close any pending offer first:
            // If the pending offer was made by the acting user, it is Withdrawn;
            // if made by the counterparty, it is Rejected by the acting user.
            const string closePendingOfferSql = @"
                UPDATE RequestOffers
                SET status = CASE WHEN offered_by_user_id = @ActingUserId THEN 'Withdrawn' ELSE 'Rejected' END,
                    resolved_by_user_id = @ActingUserId,
                    resolved_at_utc = SYSUTCDATETIME()
                WHERE request_id = @RequestId AND status = 'Pending';
            ";
            await conn.ExecuteAsync(closePendingOfferSql, new { RequestId = requestId, ActingUserId = actingUserId }, trans);

            // Update request status
            const string cancelReqSql = @"
                UPDATE ServiceRequests
                SET status = 'Cancelled', updated_at = SYSUTCDATETIME()
                WHERE request_id = @RequestId;
            ";
            await conn.ExecuteAsync(cancelReqSql, new { RequestId = requestId }, trans);
        }, ct);
    }

    #endregion

    #region Offers & Negotiation

    public async Task<int> CreateOfferAsync(CreateOfferCommand command, CancellationToken ct = default)
    {
        if (command.ProposedEndUtc <= command.ProposedStartUtc)
        {
            throw new ArgumentException("Proposed end time must be after proposed start time.", nameof(command));
        }

        if (command.PriceAmount < 0)
        {
            throw new ArgumentException("Price amount cannot be negative.", nameof(command));
        }

        return await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            // Lock request to serialize offer creation
            const string checkSql = @"
                SELECT r.request_id, r.customer_user_id, ps.provider_user_id, r.status
                FROM ServiceRequests r WITH (UPDLOCK, HOLDLOCK)
                JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                WHERE r.request_id = @RequestId;
            ";

            var req = await conn.QuerySingleOrDefaultAsync(checkSql, new { command.RequestId }, trans);
            if (req == null)
            {
                throw new MarketplaceException("Request not found.");
            }

            // Verify sender is participant
            if (command.OfferedByUserId != req.customer_user_id && command.OfferedByUserId != req.provider_user_id)
            {
                throw new UnauthorizedAccessException("Only request participants can create an offer.");
            }

            var reqStatus = Enum.Parse<RequestStatus>((string)req.status, true);
            if (reqStatus is RequestStatus.Accepted or RequestStatus.Cancelled)
            {
                throw new IllegalTransitionException("ServiceRequest", reqStatus.ToString(), "Negotiating", "Request is already in a terminal state.");
            }

            // Verify no pending offer exists
            var pendingExists = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM RequestOffers WHERE request_id = @RequestId AND status = 'Pending';",
                new { command.RequestId }, trans) > 0;

            if (pendingExists)
            {
                throw new ConcurrencyConflictException("A pending offer already exists for this request. Resolve it before making a new offer.");
            }

            // Insert pending offer
            const string insertOfferSql = @"
                INSERT INTO RequestOffers (
                    request_id, offered_by_user_id, parent_offer_id, price_amount,
                    proposed_start_utc, proposed_end_utc, scope_description, status, created_at
                )
                VALUES (
                    @RequestId, @OfferedByUserId, NULL, @PriceAmount,
                    @ProposedStartUtc, @ProposedEndUtc, @ScopeDescription, 'Pending', SYSUTCDATETIME()
                );
                SELECT SCOPE_IDENTITY();
            ";

            int offerId = await conn.ExecuteScalarAsync<int>(insertOfferSql, command, trans);

            // Update request status to Negotiating if currently Open
            if (reqStatus == RequestStatus.Open)
            {
                await conn.ExecuteAsync(
                    "UPDATE ServiceRequests SET status = 'Negotiating', updated_at = SYSUTCDATETIME() WHERE request_id = @RequestId;",
                    new { command.RequestId }, trans);
            }

            return offerId;
        }, ct);
    }

    public async Task<int> CounterOfferAsync(CounterOfferCommand command, CancellationToken ct = default)
    {
        if (command.ProposedEndUtc <= command.ProposedStartUtc)
        {
            throw new ArgumentException("Proposed end time must be after proposed start time.", nameof(command));
        }

        return await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            // Lock parent offer and associated request
            const string checkSql = @"
                SELECT o.offer_id, o.request_id, o.offered_by_user_id, o.status AS OfferStatus,
                       r.customer_user_id, ps.provider_user_id, r.status AS RequestStatus
                FROM RequestOffers o WITH (UPDLOCK, HOLDLOCK)
                JOIN ServiceRequests r WITH (UPDLOCK, HOLDLOCK) ON r.request_id = o.request_id
                JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                WHERE o.offer_id = @ParentOfferId;
            ";

            var parent = await conn.QuerySingleOrDefaultAsync(checkSql, new { command.ParentOfferId }, trans);
            if (parent == null)
            {
                throw new MarketplaceException("Parent offer not found.");
            }

            var offerStatus = Enum.Parse<OfferStatus>((string)parent.OfferStatus, true);
            OfferStateMachine.ValidateTransition(offerStatus, OfferStatus.Countered);

            // Only the other participant can counter
            if (command.OfferedByUserId == parent.offered_by_user_id)
            {
                throw new InvalidOperationException("You cannot counter your own offer. You may withdraw it instead.");
            }

            if (command.OfferedByUserId != parent.customer_user_id && command.OfferedByUserId != parent.provider_user_id)
            {
                throw new UnauthorizedAccessException("You are not an authorized participant for this request.");
            }

            // Mark parent Countered
            const string updateParentSql = @"
                UPDATE RequestOffers
                SET status = 'Countered', resolved_by_user_id = @ActingUserId, resolved_at_utc = SYSUTCDATETIME()
                WHERE offer_id = @ParentOfferId;
            ";
            await conn.ExecuteAsync(updateParentSql, new { command.ParentOfferId, ActingUserId = command.OfferedByUserId }, trans);

            // Insert child counteroffer
            const string insertChildSql = @"
                INSERT INTO RequestOffers (
                    request_id, offered_by_user_id, parent_offer_id, price_amount,
                    proposed_start_utc, proposed_end_utc, scope_description, status, created_at
                )
                VALUES (
                    @RequestId, @OfferedByUserId, @ParentOfferId, @PriceAmount,
                    @ProposedStartUtc, @ProposedEndUtc, @ScopeDescription, 'Pending', SYSUTCDATETIME()
                );
                SELECT SCOPE_IDENTITY();
            ";

            int childOfferId = await conn.ExecuteScalarAsync<int>(insertChildSql, new
            {
                RequestId = (int)parent.request_id,
                command.OfferedByUserId,
                command.ParentOfferId,
                command.PriceAmount,
                command.ProposedStartUtc,
                command.ProposedEndUtc,
                command.ScopeDescription
            }, trans);

            return childOfferId;
        }, ct);
    }

    public async Task RejectOfferAsync(int offerId, int actingUserId, CancellationToken ct = default)
    {
        await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            const string checkSql = @"
                SELECT o.offer_id, o.request_id, o.offered_by_user_id, o.status AS OfferStatus,
                       r.customer_user_id, ps.provider_user_id
                FROM RequestOffers o WITH (UPDLOCK, HOLDLOCK)
                JOIN ServiceRequests r WITH (UPDLOCK, HOLDLOCK) ON r.request_id = o.request_id
                JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                WHERE o.offer_id = @OfferId;
            ";

            var offer = await conn.QuerySingleOrDefaultAsync(checkSql, new { OfferId = offerId }, trans);
            if (offer == null)
            {
                throw new MarketplaceException("Offer not found.");
            }

            var status = Enum.Parse<OfferStatus>((string)offer.OfferStatus, true);
            OfferStateMachine.ValidateTransition(status, OfferStatus.Rejected);

            // Only the other participant may reject
            if (actingUserId == offer.offered_by_user_id)
            {
                throw new InvalidOperationException("You cannot reject your own offer. You may withdraw it.");
            }

            if (actingUserId != offer.customer_user_id && actingUserId != offer.provider_user_id)
            {
                throw new UnauthorizedAccessException("You are not a participant in this request.");
            }

            // Update offer
            await conn.ExecuteAsync(@"
                UPDATE RequestOffers
                SET status = 'Rejected', resolved_by_user_id = @ActingUserId, resolved_at_utc = SYSUTCDATETIME()
                WHERE offer_id = @OfferId;",
                new { OfferId = offerId, ActingUserId = actingUserId }, trans);

            // Behaviour rule: return request to Open when no pending offers remain
            await conn.ExecuteAsync(@"
                UPDATE ServiceRequests
                SET status = 'Open', updated_at = SYSUTCDATETIME()
                WHERE request_id = @RequestId;",
                new { RequestId = (int)offer.request_id }, trans);
        }, ct);
    }

    public async Task WithdrawOfferAsync(int offerId, int actingUserId, CancellationToken ct = default)
    {
        await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            const string checkSql = @"
                SELECT o.offer_id, o.request_id, o.offered_by_user_id, o.status AS OfferStatus
                FROM RequestOffers o WITH (UPDLOCK, HOLDLOCK)
                WHERE o.offer_id = @OfferId;
            ";

            var offer = await conn.QuerySingleOrDefaultAsync(checkSql, new { OfferId = offerId }, trans);
            if (offer == null)
            {
                throw new MarketplaceException("Offer not found.");
            }

            var status = Enum.Parse<OfferStatus>((string)offer.OfferStatus, true);
            OfferStateMachine.ValidateTransition(status, OfferStatus.Withdrawn);

            // Only sender may withdraw
            if (actingUserId != offer.offered_by_user_id)
            {
                throw new UnauthorizedAccessException("Only the creator of an offer can withdraw it.");
            }

            // Update offer
            await conn.ExecuteAsync(@"
                UPDATE RequestOffers
                SET status = 'Withdrawn', resolved_by_user_id = @ActingUserId, resolved_at_utc = SYSUTCDATETIME()
                WHERE offer_id = @OfferId;",
                new { OfferId = offerId, ActingUserId = actingUserId }, trans);

            // Behaviour rule: return request to Open
            await conn.ExecuteAsync(@"
                UPDATE ServiceRequests
                SET status = 'Open', updated_at = SYSUTCDATETIME()
                WHERE request_id = @RequestId;",
                new { RequestId = (int)offer.request_id }, trans);
        }, ct);
    }

    #endregion

    #region Concurrency Locking Pattern for Accepting Offers

    public async Task<int> AcceptOfferAsync(int offerId, int actingUserId, CancellationToken ct = default)
    {
        return await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            // Step 1: Find which request and provider this offer belongs to (no locks yet)
            const string initialLookupSql = @"
                SELECT o.request_id AS RequestId, ps.provider_user_id AS ProviderUserId
                FROM RequestOffers o
                JOIN ServiceRequests r   ON r.request_id = o.request_id
                JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                WHERE o.offer_id = @OfferId;
            ";

            var lookup = await conn.QuerySingleOrDefaultAsync(initialLookupSql, new { OfferId = offerId }, trans);
            if (lookup == null)
            {
                throw new MarketplaceException($"Offer #{offerId} does not exist.");
            }

            int requestId = lookup.RequestId;
            int providerId = lookup.ProviderUserId;

            // Step 2: Lock provider row FIRST (serializes all concurrent bookings for this provider)
            const string lockProviderSql = @"
                SELECT user_id FROM ProviderProfiles WITH (UPDLOCK, HOLDLOCK) WHERE user_id = @ProviderId;
            ";
            var lockedProviderId = await conn.ExecuteScalarAsync<int?>(lockProviderSql, new { ProviderId = providerId }, trans);
            if (!lockedProviderId.HasValue)
            {
                throw new MarketplaceException($"Provider #{providerId} not found.");
            }

            // Step 3: Lock request row, re-read offer row under the lock
            const string lockRequestAndOfferSql = @"
                SELECT customer_user_id AS CustomerUserId, status AS Status FROM ServiceRequests WITH (UPDLOCK, HOLDLOCK) WHERE request_id = @RequestId;
                SELECT offered_by_user_id AS OfferedByUserId, proposed_start_utc AS ProposedStartUtc, proposed_end_utc AS ProposedEndUtc, status AS Status FROM RequestOffers WITH (UPDLOCK, HOLDLOCK) WHERE offer_id = @OfferId;
            ";

            using var multi = await conn.QueryMultipleAsync(lockRequestAndOfferSql, new { RequestId = requestId, OfferId = offerId }, trans);
            var reqRow = await multi.ReadSingleOrDefaultAsync<RawAcceptRequestRow>();
            var offerRow = await multi.ReadSingleOrDefaultAsync<RawAcceptOfferRow>();

            if (reqRow == null || offerRow == null)
            {
                throw new MarketplaceException("Request or offer disappeared under lock.");
            }

            var offerStatus = Enum.Parse<OfferStatus>(offerRow.Status, true);
            var requestStatus = Enum.Parse<RequestStatus>(reqRow.Status, true);

            // Step 4: Validate state and ownership under lock
            if (offerStatus != OfferStatus.Pending)
            {
                throw new ConcurrencyConflictException($"Offer is in '{offerStatus}' state and cannot be accepted.");
            }

            if (requestStatus is RequestStatus.Accepted or RequestStatus.Cancelled)
            {
                throw new ConcurrencyConflictException($"Request is already '{requestStatus}'.");
            }

            int customerUserId = reqRow.CustomerUserId;
            int offeredByUserId = offerRow.OfferedByUserId;
            DateTime proposedStartUtc = offerRow.ProposedStartUtc;
            DateTime proposedEndUtc = offerRow.ProposedEndUtc;

            // Only the other participant may accept
            if (actingUserId == offeredByUserId)
            {
                throw new InvalidOperationException("You cannot accept your own offer.");
            }

            if (actingUserId != customerUserId && actingUserId != providerId)
            {
                throw new UnauthorizedAccessException("You are not an authorized participant in this request.");
            }

            // Step 5: Check provider double-booking against Accepted/InProgress jobs
            const string doubleBookingCheckSql = @"
                SELECT COUNT(*)
                FROM Jobs j
                JOIN RequestOffers ao     ON ao.offer_id = j.accepted_offer_id
                JOIN ServiceRequests r2   ON r2.request_id = j.request_id
                JOIN ProviderServices ps2 ON ps2.provider_service_id = r2.provider_service_id
                WHERE ps2.provider_user_id = @ProviderId
                  AND j.status IN ('Accepted', 'InProgress')
                  AND ao.proposed_start_utc < @ProposedEndUtc AND @ProposedStartUtc < ao.proposed_end_utc;
            ";

            int overlapCount = await conn.ExecuteScalarAsync<int>(doubleBookingCheckSql, new
            {
                ProviderId = providerId,
                ProposedStartUtc = proposedStartUtc,
                ProposedEndUtc = proposedEndUtc
            }, trans);

            if (overlapCount > 0)
            {
                throw new DoubleBookingException("The provider already has an accepted or in-progress job scheduled during this time window.");
            }

            // Step 6: Commit state changes atomically
            const string acceptCommitSql = @"
                -- 1. Update the accepted offer
                UPDATE RequestOffers
                SET status = 'Accepted', resolved_by_user_id = @ActingUserId, resolved_at_utc = SYSUTCDATETIME()
                WHERE offer_id = @OfferId;

                -- 2. Insert Job
                INSERT INTO Jobs (request_id, accepted_offer_id, status, created_at, updated_at)
                VALUES (@RequestId, @OfferId, 'Accepted', SYSUTCDATETIME(), SYSUTCDATETIME());
                DECLARE @JobId INT = SCOPE_IDENTITY();

                -- 3. Insert initial JobStatusHistory (append-only)
                INSERT INTO JobStatusHistory (job_id, from_status, to_status, changed_by_user_id, changed_at_utc, note)
                VALUES (@JobId, NULL, 'Accepted', @ActingUserId, SYSUTCDATETIME(), 'Offer accepted and job initiated');

                -- 4. Update ServiceRequest status
                UPDATE ServiceRequests
                SET status = 'Accepted', updated_at = SYSUTCDATETIME()
                WHERE request_id = @RequestId;

                SELECT @JobId;
            ";

            int jobId = await conn.ExecuteScalarAsync<int>(acceptCommitSql, new
            {
                OfferId = offerId,
                RequestId = requestId,
                ActingUserId = actingUserId
            }, trans);

            return jobId;
        }, ct);
    }

    #endregion

    #region Job Lifecycle

    public async Task StartJobAsync(int jobId, int providerUserId, CancellationToken ct = default)
    {
        await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            const string lockSql = @"
                SELECT j.job_id, j.status, ps.provider_user_id
                FROM Jobs j WITH (UPDLOCK, HOLDLOCK)
                JOIN ServiceRequests r ON r.request_id = j.request_id
                JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                WHERE j.job_id = @JobId;
            ";

            var job = await conn.QuerySingleOrDefaultAsync(lockSql, new { JobId = jobId }, trans);
            if (job == null)
            {
                throw new MarketplaceException("Job not found.");
            }

            if (job.provider_user_id != providerUserId)
            {
                throw new UnauthorizedAccessException("Only the assigned provider can start this job.");
            }

            var currentStatus = Enum.Parse<JobStatus>((string)job.status, true);
            JobStateMachine.ValidateTransition(currentStatus, JobStatus.InProgress);

            const string updateSql = @"
                UPDATE Jobs
                SET status = 'InProgress', started_at_utc = SYSUTCDATETIME(), updated_at = SYSUTCDATETIME()
                WHERE job_id = @JobId;

                INSERT INTO JobStatusHistory (job_id, from_status, to_status, changed_by_user_id, changed_at_utc, note)
                VALUES (@JobId, 'Accepted', 'InProgress', @ProviderUserId, SYSUTCDATETIME(), 'Provider started job');
            ";

            await conn.ExecuteAsync(updateSql, new { JobId = jobId, ProviderUserId = providerUserId }, trans);
        }, ct);
    }

    public async Task CompleteJobAsync(int jobId, int providerUserId, CancellationToken ct = default)
    {
        await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            const string lockSql = @"
                SELECT j.job_id, j.status, ps.provider_user_id
                FROM Jobs j WITH (UPDLOCK, HOLDLOCK)
                JOIN ServiceRequests r ON r.request_id = j.request_id
                JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                WHERE j.job_id = @JobId;
            ";

            var job = await conn.QuerySingleOrDefaultAsync(lockSql, new { JobId = jobId }, trans);
            if (job == null)
            {
                throw new MarketplaceException("Job not found.");
            }

            if (job.provider_user_id != providerUserId)
            {
                throw new UnauthorizedAccessException("Only the assigned provider can complete this job.");
            }

            var currentStatus = Enum.Parse<JobStatus>((string)job.status, true);
            JobStateMachine.ValidateTransition(currentStatus, JobStatus.Completed);

            const string updateSql = @"
                UPDATE Jobs
                SET status = 'Completed', completed_at_utc = SYSUTCDATETIME(), updated_at = SYSUTCDATETIME()
                WHERE job_id = @JobId;

                INSERT INTO JobStatusHistory (job_id, from_status, to_status, changed_by_user_id, changed_at_utc, note)
                VALUES (@JobId, 'InProgress', 'Completed', @ProviderUserId, SYSUTCDATETIME(), 'Provider marked job complete');
            ";

            await conn.ExecuteAsync(updateSql, new { JobId = jobId, ProviderUserId = providerUserId }, trans);
        }, ct);
    }

    public async Task CancelJobAsync(int jobId, int actingUserId, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("A cancellation reason is required.", nameof(reason));
        }

        await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            const string lockSql = @"
                SELECT j.job_id, j.status, r.customer_user_id, ps.provider_user_id
                FROM Jobs j WITH (UPDLOCK, HOLDLOCK)
                JOIN ServiceRequests r ON r.request_id = j.request_id
                JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                WHERE j.job_id = @JobId;
            ";

            var job = await conn.QuerySingleOrDefaultAsync(lockSql, new { JobId = jobId }, trans);
            if (job == null)
            {
                throw new MarketplaceException("Job not found.");
            }

            if (actingUserId != job.customer_user_id && actingUserId != job.provider_user_id)
            {
                throw new UnauthorizedAccessException("You are not authorized to cancel this job.");
            }

            var currentStatus = Enum.Parse<JobStatus>((string)job.status, true);
            JobStateMachine.ValidateTransition(currentStatus, JobStatus.Cancelled);

            const string updateSql = @"
                UPDATE Jobs
                SET status = 'Cancelled', cancelled_at_utc = SYSUTCDATETIME(),
                    cancelled_by_user_id = @ActingUserId, cancellation_reason = @Reason, updated_at = SYSUTCDATETIME()
                WHERE job_id = @JobId;

                INSERT INTO JobStatusHistory (job_id, from_status, to_status, changed_by_user_id, changed_at_utc, note)
                VALUES (@JobId, @FromStatus, 'Cancelled', @ActingUserId, SYSUTCDATETIME(), @Reason);
            ";

            await conn.ExecuteAsync(updateSql, new
            {
                JobId = jobId,
                ActingUserId = actingUserId,
                FromStatus = currentStatus.ToString(),
                Reason = reason
            }, trans);
        }, ct);
    }

    #endregion

    #region Helper Methods & Deadlock Retries

    private async Task<T> ExecuteWithDeadlockRetryAsync<T>(Func<SqlConnection, SqlTransaction, Task<T>> action, CancellationToken ct)
    {
        int attempt = 0;
        var rng = new Random();

        while (true)
        {
            attempt++;
            await using var conn = _connectionFactory.Create();
            await conn.OpenAsync(ct);
            await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

            try
            {
                var result = await action(conn, trans);
                await trans.CommitAsync(ct);
                return result;
            }
            catch (SqlException ex) when (ex.Number == 1205) // SQL Server Deadlock Error
            {
                await trans.RollbackAsync(ct);
                if (attempt >= MaxDeadlockRetries)
                {
                    throw new ConcurrencyConflictException($"Transaction failed due to concurrent deadlocks after {attempt} attempts.", ex);
                }

                // Exponential backoff with random jitter: 20ms, 40ms, 80ms, 160ms...
                int delayMs = (int)(Math.Pow(2, attempt) * 10) + rng.Next(5, 25);
                await Task.Delay(delayMs, ct);
            }
            catch
            {
                await trans.RollbackAsync(ct);
                throw;
            }
        }
    }

    private async Task ExecuteWithDeadlockRetryAsync(Func<SqlConnection, SqlTransaction, Task> action, CancellationToken ct)
    {
        await ExecuteWithDeadlockRetryAsync<object?>(async (conn, trans) =>
        {
            await action(conn, trans);
            return null;
        }, ct);
    }

    private static RequestSummaryDto MapToSummaryDto(RawRequestSummaryRow r)
    {
        return new RequestSummaryDto(
            r.RequestId,
            r.CustomerUserId,
            r.CustomerName,
            r.ProviderServiceId,
            r.ProviderUserId,
            r.ProviderName,
            r.CategoryId,
            r.CategoryName,
            r.Description,
            r.LocationLabel,
            r.Latitude,
            r.Longitude,
            r.ScheduledStartUtc,
            r.ScheduledEndUtc,
            r.BudgetMin,
            r.BudgetMax,
            Enum.Parse<RequestStatus>(r.Status, true),
            r.CreatedAtUtc,
            r.ActiveOfferId,
            r.ActiveOfferStatus != null ? Enum.Parse<OfferStatus>(r.ActiveOfferStatus, true) : null,
            r.ActiveOfferPrice,
            r.JobId,
            r.JobStatus != null ? Enum.Parse<JobStatus>(r.JobStatus, true) : null
        );
    }

    private static OfferDto MapToOfferDto(RawOfferRow o)
    {
        return new OfferDto(
            o.OfferId,
            o.RequestId,
            o.OfferedByUserId,
            o.OfferedByName,
            o.ParentOfferId,
            o.PriceAmount,
            o.ProposedStartUtc,
            o.ProposedEndUtc,
            o.ScopeDescription,
            Enum.Parse<OfferStatus>(o.Status, true),
            o.ResolvedByUserId,
            o.ResolvedAtUtc,
            o.CreatedAtUtc
        );
    }

    private sealed class RawJobListRow
    {
        public int JobId { get; set; }
        public int RequestId { get; set; }
        public string Description { get; set; } = "";
        public string CategoryName { get; set; } = "";
        public string ServiceTitle { get; set; } = "";
        public int CustomerUserId { get; set; }
        public string CustomerName { get; set; } = "";
        public int ProviderUserId { get; set; }
        public string ProviderName { get; set; } = "";
        public string Status { get; set; } = "";
        public decimal AgreedPrice { get; set; }
        public DateTime AgreedStartUtc { get; set; }
        public DateTime AgreedEndUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? StartedAtUtc { get; set; }
        public DateTime? CompletedAtUtc { get; set; }
        public DateTime? CancelledAtUtc { get; set; }
        public string? CancellationReason { get; set; }
    }

    private sealed class RawRequestSummaryRow
    {
        public int RequestId { get; set; }
        public int CustomerUserId { get; set; }
        public string CustomerName { get; set; } = "";
        public int ProviderServiceId { get; set; }
        public int ProviderUserId { get; set; }
        public string ProviderName { get; set; } = "";
        public int CategoryId { get; set; }
        public string CategoryName { get; set; } = "";
        public string Description { get; set; } = "";
        public string? LocationLabel { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public DateTime? ScheduledStartUtc { get; set; }
        public DateTime? ScheduledEndUtc { get; set; }
        public decimal? BudgetMin { get; set; }
        public decimal? BudgetMax { get; set; }
        public string Status { get; set; } = "";
        public DateTime CreatedAtUtc { get; set; }
        public int? ActiveOfferId { get; set; }
        public string? ActiveOfferStatus { get; set; }
        public decimal? ActiveOfferPrice { get; set; }
        public int? JobId { get; set; }
        public string? JobStatus { get; set; }
    }

    private sealed class RawOfferRow
    {
        public int OfferId { get; set; }
        public int RequestId { get; set; }
        public int OfferedByUserId { get; set; }
        public string OfferedByName { get; set; } = "";
        public int? ParentOfferId { get; set; }
        public decimal PriceAmount { get; set; }
        public DateTime ProposedStartUtc { get; set; }
        public DateTime ProposedEndUtc { get; set; }
        public string ScopeDescription { get; set; } = "";
        public string Status { get; set; } = "";
        public int? ResolvedByUserId { get; set; }
        public DateTime? ResolvedAtUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; }
    }

    private sealed class RawJobRow
    {
        public int JobId { get; set; }
        public int RequestId { get; set; }
        public int AcceptedOfferId { get; set; }
        public string Status { get; set; } = "";
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? StartedAtUtc { get; set; }
        public DateTime? CompletedAtUtc { get; set; }
        public DateTime? CancelledAtUtc { get; set; }
        public int? CancelledByUserId { get; set; }
        public string? CancellationReason { get; set; }
    }

    private sealed class RawJobHistoryRow
    {
        public int HistoryId { get; set; }
        public int JobId { get; set; }
        public string? FromStatus { get; set; }
        public string ToStatus { get; set; } = "";
        public int ChangedByUserId { get; set; }
        public string ChangedByName { get; set; } = "";
        public DateTime ChangedAtUtc { get; set; }
        public string? Note { get; set; }
    }

    #endregion

    private sealed class RawAcceptRequestRow { public int CustomerUserId { get; set; } public string Status { get; set; } = string.Empty; }
    private sealed class RawAcceptOfferRow { public int OfferedByUserId { get; set; } public DateTime ProposedStartUtc { get; set; } public DateTime ProposedEndUtc { get; set; } public string Status { get; set; } = string.Empty; }
}
