using System.Data;
using Availync.Core.Models;
using Availync.Data.Marketplace.StateMachines;
using Availync.Data.Messaging;
using Availync.Data.Notifications;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Availync.Data.Marketplace;

public class MarketplaceRepository : IMarketplaceRepository
{
    private readonly ISqlConnectionFactory _connectionFactory;
    private readonly INotificationRepository _notifications;
    private readonly IMessagingRepository _messaging;
    private const int MaxDeadlockRetries = 5;

    public MarketplaceRepository(
        ISqlConnectionFactory connectionFactory,
        INotificationRepository? notifications = null,
        IMessagingRepository? messaging = null)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _notifications = notifications ?? new NotificationRepository(_connectionFactory);
        _messaging = messaging ?? new MessagingRepository(_connectionFactory, _notifications);
    }

    public async Task<int?> GetJobProviderUserIdAsync(int jobId, CancellationToken ct = default)
    {
        if (jobId <= 0)
            return null;

        const string sql = """
            SELECT ps.provider_user_id
            FROM dbo.Jobs j
            INNER JOIN dbo.ServiceRequests sr ON sr.request_id = j.request_id
            INNER JOIN dbo.ProviderServices ps ON ps.provider_service_id = sr.provider_service_id
            WHERE j.job_id = @JobId;
            """;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        return await conn.ExecuteScalarAsync<int?>(new CommandDefinition(sql, new { JobId = jobId }, cancellationToken: ct));
    }

    #region Requests

    public async Task<int> CreateRequestAsync(CreateRequestCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.CustomerUserId <= 0 || command.ProviderServiceId <= 0)
            throw new ArgumentException("Customer and provider service IDs must be positive.");
        if (string.IsNullOrWhiteSpace(command.Description) || command.Description.Length > 2000)
            throw new ArgumentException("Description is required and cannot exceed 2000 characters.");
        if (!double.IsFinite(command.Latitude) || command.Latitude is < -90 or > 90 ||
            !double.IsFinite(command.Longitude) || command.Longitude is < -180 or > 180)
            throw new ArgumentException("Valid finite latitude and longitude coordinates are required.");
        if (command.ScheduledStartUtc.HasValue != command.ScheduledEndUtc.HasValue ||
            (command.ScheduledStartUtc.HasValue && command.ScheduledEndUtc!.Value <= command.ScheduledStartUtc.Value))
            throw new ArgumentException("A valid schedule must provide both UTC endpoints, with end after start.");
        if (command.ScheduledStartUtc.HasValue &&
            (command.ScheduledStartUtc.Value.Kind != DateTimeKind.Utc || command.ScheduledEndUtc!.Value.Kind != DateTimeKind.Utc))
            throw new ArgumentException("Schedule timestamps must be UTC DateTime values.");
        if ((command.BudgetMin.HasValue && command.BudgetMin.Value < 0) ||
            (command.BudgetMax.HasValue && command.BudgetMax.Value < 0) ||
            (command.BudgetMin.HasValue && command.BudgetMax.HasValue && command.BudgetMin.Value > command.BudgetMax.Value))
            throw new ArgumentException("Budget values must be non-negative and minimum cannot exceed maximum.");
        if (command.LocationLabel?.Length > 250 || command.AddressText?.Length > 500 ||
            (command.LocationSource != "GPS" && command.LocationSource != "Area"))
            throw new ArgumentException("Location fields are invalid or exceed their database limits.");

        const string insertSql = @"
            INSERT INTO dbo.ServiceRequests (
                customer_user_id, provider_service_id, description, location_label, address_text,
                latitude, longitude, location_source, scheduled_start_utc, scheduled_end_utc,
                budget_min, budget_max, status, created_at, updated_at
            )
            VALUES (
                @CustomerUserId, @ProviderServiceId, @Description, @LocationLabel, @AddressText,
                @Latitude, @Longitude, @LocationSource, @ScheduledStartUtc, @ScheduledEndUtc,
                @BudgetMin, @BudgetMax, 'Open', SYSUTCDATETIME(), SYSUTCDATETIME()
            );
            SELECT CAST(SCOPE_IDENTITY() AS int);
        ";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        var providerId = await conn.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT provider_user_id FROM dbo.ProviderServices WHERE provider_service_id = @ProviderServiceId;",
            command, cancellationToken: ct));
        if (!providerId.HasValue)
            throw new UnauthorizedAccessException("The selected provider service is not eligible for this request.");

        if (providerId.Value == command.CustomerUserId)
            throw new ArgumentException("You cannot submit a service request to your own provider listing.");

        await using var transaction = await conn.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {

            var lockedProfileId = await conn.ExecuteScalarAsync<int?>(new CommandDefinition(
                "SELECT user_id FROM dbo.ProviderProfiles WITH (UPDLOCK, HOLDLOCK) WHERE user_id = @ProviderId;",
                new { ProviderId = providerId.Value }, transaction, cancellationToken: ct));
            if (!lockedProfileId.HasValue)
                throw new UnauthorizedAccessException("The selected provider profile is not eligible for this request.");

            var activeProvider = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM dbo.AspNetUsers WITH (UPDLOCK, HOLDLOCK) WHERE Id = @ProviderId AND IsActive = 1 AND EmailConfirmed = 1;",
                new { ProviderId = providerId.Value }, transaction, cancellationToken: ct));
            if (activeProvider != 1)
                throw new UnauthorizedAccessException("The provider account is not active and verified.");

            const string serviceEligibilitySql = @"
                SELECT COUNT(*)
                FROM dbo.ProviderServices ps WITH (UPDLOCK, HOLDLOCK)
                INNER JOIN dbo.ProviderProfiles pp ON pp.user_id = ps.provider_user_id
                INNER JOIN dbo.ServiceCategories category WITH (UPDLOCK, HOLDLOCK)
                    ON category.category_id = ps.category_id
                CROSS APPLY
                (
                    SELECT POWER(SIN(RADIANS(CAST(pp.latitude AS float) - @Latitude) / 2.0), 2)
                         + COS(RADIANS(@Latitude)) * COS(RADIANS(CAST(pp.latitude AS float)))
                         * POWER(SIN(RADIANS(CAST(pp.longitude AS float) - @Longitude) / 2.0), 2) AS h
                ) distance
                WHERE ps.provider_service_id = @ProviderServiceId
                  AND ps.provider_user_id = @ProviderId
                  AND ps.is_active = 1
                  AND category.is_active = 1
                  AND pp.profile_status = 'Active'
                  AND 6371.0 * 2.0 * ASIN(SQRT(CASE WHEN distance.h > 1 THEN 1 ELSE distance.h END)) <= pp.service_radius_km;";
            var serviceEligible = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                serviceEligibilitySql, new { command.ProviderServiceId, ProviderId = providerId.Value, command.Latitude, command.Longitude },
                transaction, cancellationToken: ct));
            if (serviceEligible != 1)
                throw new UnauthorizedAccessException("The provider service, category, or geographic service radius is not eligible for this request.");

            var activeCustomer = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM dbo.AspNetUsers WITH (UPDLOCK, HOLDLOCK) WHERE Id = @CustomerUserId AND IsActive = 1 AND EmailConfirmed = 1;",
                new { command.CustomerUserId }, transaction, cancellationToken: ct));
            if (activeCustomer != 1)
                throw new UnauthorizedAccessException("The customer account is not active and verified.");

            int requestId = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                insertSql, command, transaction, cancellationToken: ct));

            var sqlTrans = (SqlTransaction)transaction;

            await _notifications.CreateInTransactionAsync(conn, sqlTrans, new CreateNotificationCommand(
                RecipientUserId: command.CustomerUserId,
                EventType: NotificationEventTypes.RequestCreated,
                Title: $"Request #{requestId} submitted",
                Description: $"Your service request (#{requestId}) has been sent to the provider.",
                RelatedEntityType: "ServiceRequest",
                RelatedEntityId: requestId,
                DedupeKey: $"req-created:{requestId}:cust"), ct);

            await _notifications.CreateInTransactionAsync(conn, sqlTrans, new CreateNotificationCommand(
                RecipientUserId: providerId.Value,
                EventType: NotificationEventTypes.NewRequestOpportunity,
                Title: $"New service request #{requestId}",
                Description: $"A customer submitted Request #{requestId} for your service.",
                RelatedEntityType: "ServiceRequest",
                RelatedEntityId: requestId,
                DedupeKey: $"req-created:{requestId}:prov"), ct);

            var adminIds = await _notifications.GetAdminUserIdsAsync(conn, sqlTrans, ct);
            foreach (int adminId in adminIds)
            {
                await _notifications.CreateInTransactionAsync(conn, sqlTrans, new CreateNotificationCommand(
                    RecipientUserId: adminId,
                    EventType: NotificationEventTypes.RequestCreatedAdmin,
                    Title: $"New request #{requestId}",
                    Description: $"Service Request #{requestId} was created on the platform.",
                    RelatedEntityType: "ServiceRequest",
                    RelatedEntityId: requestId,
                    DedupeKey: $"req-created:{requestId}:admin:{adminId}"), ct);
            }

            await transaction.CommitAsync(ct);
            return requestId;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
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
                j.status AS JobStatus,
                conv.conversation_id AS ConversationId,
                conv.status AS ConversationStatus
            FROM ServiceRequests r
            JOIN AspNetUsers cu ON cu.Id = r.customer_user_id
            JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
            JOIN AspNetUsers pu ON pu.Id = ps.provider_user_id
            JOIN ServiceCategories sc ON sc.category_id = ps.category_id
            LEFT JOIN RequestOffers active_o ON active_o.request_id = r.request_id AND active_o.status = 'Pending'
            LEFT JOIN Jobs j ON j.request_id = r.request_id
            LEFT JOIN Conversations conv ON conv.request_id = r.request_id AND conv.customer_user_id = r.customer_user_id AND conv.provider_user_id = ps.provider_user_id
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
                j.status AS JobStatus,
                conv.conversation_id AS ConversationId,
                conv.status AS ConversationStatus
            FROM ServiceRequests r
            JOIN AspNetUsers cu ON cu.Id = r.customer_user_id
            JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
            JOIN AspNetUsers pu ON pu.Id = ps.provider_user_id
            JOIN ServiceCategories sc ON sc.category_id = ps.category_id
            LEFT JOIN RequestOffers active_o ON active_o.request_id = r.request_id AND active_o.status = 'Pending'
            LEFT JOIN Jobs j ON j.request_id = r.request_id
            LEFT JOIN Conversations conv ON conv.request_id = r.request_id AND conv.customer_user_id = r.customer_user_id AND conv.provider_user_id = ps.provider_user_id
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
        string? role = null,
        CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, 1_000_000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        int offset = (page - 1) * pageSize;

        string roleFilter = role?.Trim().ToLowerInvariant() switch
        {
            "customer" => "r.customer_user_id = @UserId",
            "provider" => "ps.provider_user_id = @UserId",
            null or "" => "(r.customer_user_id = @UserId OR ps.provider_user_id = @UserId)",
            _ => throw new ArgumentException("Role filter must be 'customer' or 'provider'.", nameof(role))
        };

        string sql = $"""
            SELECT COUNT(*)
            FROM dbo.Jobs j
            INNER JOIN dbo.ServiceRequests r
                ON r.request_id = j.request_id
            INNER JOIN dbo.ProviderServices ps
                ON ps.provider_service_id = r.provider_service_id
            WHERE {roleFilter}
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
                j.cancellation_reason AS CancellationReason,
                conv.conversation_id AS ConversationId,
                conv.status AS ConversationStatus,
                CASE WHEN EXISTS (
                    SELECT 1 FROM dbo.Reviews rv WHERE rv.job_id = j.job_id
                ) THEN CAST(1 AS BIT) ELSE CAST(0 AS BIT) END AS HasReview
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
            LEFT JOIN dbo.Conversations conv
                ON conv.request_id = j.request_id
               AND conv.customer_user_id = r.customer_user_id
               AND conv.provider_user_id = ps.provider_user_id
            WHERE {roleFilter}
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
                row.CancellationReason,
                row.ConversationId,
                row.ConversationStatus,
                row.HasReview))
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
                COALESCE(SUM(CASE WHEN j.status = 'Cancelled' THEN 1 ELSE 0 END), 0) AS CancelledJobs,
                CAST(COALESCE(SUM(CASE WHEN j.status = 'Completed' THEN accepted.price_amount ELSE 0 END), 0) AS DECIMAL(18,2)) AS TotalSpentPkr,
                CAST(COALESCE(SUM(CASE WHEN j.status = 'Completed' AND j.completed_at_utc >= DATEADD(day, -30, SYSUTCDATETIME()) THEN accepted.price_amount ELSE 0 END), 0) AS DECIMAL(18,2)) AS SpentLast30DaysPkr,
                CAST(COALESCE(SUM(CASE WHEN j.status IN ('Accepted','InProgress') THEN accepted.price_amount ELSE 0 END), 0) AS DECIMAL(18,2)) AS ActiveCommittedSpendPkr
            FROM dbo.ServiceRequests r
            LEFT JOIN dbo.Jobs j ON j.request_id = r.request_id
            LEFT JOIN dbo.RequestOffers accepted ON accepted.offer_id = j.accepted_offer_id
                                               AND accepted.request_id = j.request_id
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
                j.status AS JobStatus,
                conv.conversation_id AS ConversationId,
                conv.status AS ConversationStatus
            FROM ServiceRequests r
            JOIN AspNetUsers cu ON cu.Id = r.customer_user_id
            JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
            JOIN AspNetUsers pu ON pu.Id = ps.provider_user_id
            JOIN ServiceCategories sc ON sc.category_id = ps.category_id
            LEFT JOIN RequestOffers active_o ON active_o.request_id = r.request_id AND active_o.status = 'Pending'
            LEFT JOIN Jobs j ON j.request_id = r.request_id
            LEFT JOIN Conversations conv ON conv.request_id = r.request_id AND conv.customer_user_id = r.customer_user_id AND conv.provider_user_id = ps.provider_user_id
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

            const string lockSql = @"
                SELECT r.request_id, r.customer_user_id, ps.provider_user_id, r.status
                FROM ServiceRequests r WITH (UPDLOCK, HOLDLOCK)
                JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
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

            const string closePendingOfferSql = @"
                UPDATE RequestOffers
                SET status = CASE WHEN offered_by_user_id = @ActingUserId THEN 'Withdrawn' ELSE 'Rejected' END,
                    resolved_by_user_id = @ActingUserId,
                    resolved_at_utc = SYSUTCDATETIME()
                WHERE request_id = @RequestId AND status = 'Pending';
            ";
            await conn.ExecuteAsync(closePendingOfferSql, new { RequestId = requestId, ActingUserId = actingUserId }, trans);

            const string cancelReqSql = @"
                UPDATE ServiceRequests
                SET status = 'Cancelled', updated_at = SYSUTCDATETIME()
                WHERE request_id = @RequestId;
            ";
            await conn.ExecuteAsync(cancelReqSql, new { RequestId = requestId }, trans);

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: (int)req.customer_user_id,
                EventType: NotificationEventTypes.RequestCancelled,
                Title: $"Request #{requestId} cancelled",
                Description: $"Your service request (#{requestId}) has been cancelled.",
                RelatedEntityType: "ServiceRequest",
                RelatedEntityId: requestId,
                DedupeKey: $"req-cancelled:{requestId}:cust"), ct);

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: (int)req.provider_user_id,
                EventType: NotificationEventTypes.RequestCancelled,
                Title: $"Request #{requestId} cancelled",
                Description: $"Service Request #{requestId} was cancelled by the customer.",
                RelatedEntityType: "ServiceRequest",
                RelatedEntityId: requestId,
                DedupeKey: $"req-cancelled:{requestId}:prov"), ct);
        }, ct);
    }

    #endregion

    #region Offers & Negotiation

    public async Task<int> CreateOfferAsync(CreateOfferCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.RequestId <= 0 || command.OfferedByUserId <= 0)
            throw new ArgumentException("Request and user IDs must be positive.", nameof(command));
        if (command.ProposedEndUtc <= command.ProposedStartUtc ||
            command.ProposedStartUtc.Kind != DateTimeKind.Utc ||
            command.ProposedEndUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("A valid UTC offer interval is required.", nameof(command));
        if (command.PriceAmount <= 0)
            throw new ArgumentException("Price amount must be greater than zero.", nameof(command));
        if (string.IsNullOrWhiteSpace(command.ScopeDescription) || command.ScopeDescription.Length > 1000)
            throw new ArgumentException("Scope description is required and cannot exceed 1000 characters.", nameof(command));

        return await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {

            const string providerLookupSql = @"
                SELECT ps.provider_user_id AS ProviderUserId
                FROM ServiceRequests r
                INNER JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                WHERE r.request_id = @RequestId;";
            var providerId = await conn.ExecuteScalarAsync<int?>(providerLookupSql,
                new { command.RequestId }, trans);
            if (!providerId.HasValue)
                throw new MarketplaceException("Request not found.");
            if (command.OfferedByUserId != providerId.Value)
                throw new UnauthorizedAccessException("Only the assigned provider can create an initial offer.");

            const string lockProviderSql = @"
                SELECT pp.user_id
                FROM ProviderProfiles pp WITH (UPDLOCK, HOLDLOCK)
                INNER JOIN AspNetUsers provider WITH (UPDLOCK, HOLDLOCK) ON provider.Id = pp.user_id
                WHERE pp.user_id = @ProviderId AND pp.profile_status = 'Active'
                  AND provider.IsActive = 1 AND provider.EmailConfirmed = 1;";
            var lockedProviderId = await conn.ExecuteScalarAsync<int?>(lockProviderSql,
                new { ProviderId = providerId.Value }, trans);
            if (!lockedProviderId.HasValue)
                throw new UnauthorizedAccessException("The provider account or profile is no longer eligible to submit offers.");

            const string eligibilitySql = @"
                SELECT COUNT(*)
                FROM ProviderServices ps WITH (UPDLOCK, HOLDLOCK)
                INNER JOIN ServiceCategories category WITH (UPDLOCK, HOLDLOCK) ON category.category_id = ps.category_id
                WHERE ps.provider_service_id = (SELECT provider_service_id FROM ServiceRequests WHERE request_id = @RequestId)
                  AND ps.provider_user_id = @ProviderId AND ps.is_active = 1 AND category.is_active = 1;";
            if (await conn.ExecuteScalarAsync<int>(eligibilitySql,
                new { ProviderId = providerId.Value, command.RequestId }, trans) != 1)
                throw new UnauthorizedAccessException("The provider service or category is no longer eligible to submit offers.");

            const string checkSql = @"
                SELECT r.request_id, r.customer_user_id, ps.provider_user_id, r.status
                FROM ServiceRequests r WITH (UPDLOCK, HOLDLOCK)
                JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                WHERE r.request_id = @RequestId;";
            var req = await conn.QuerySingleOrDefaultAsync(checkSql, new { command.RequestId }, trans);
            if (req == null)
                throw new MarketplaceException("Request not found.");

            var reqStatus = Enum.Parse<RequestStatus>((string)req.status, true);
            if (reqStatus is RequestStatus.Accepted or RequestStatus.Cancelled)
                throw new IllegalTransitionException("ServiceRequest", reqStatus.ToString(), "Negotiating", "Request is already in a terminal state.");

            var pendingExists = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM RequestOffers WHERE request_id = @RequestId AND status = 'Pending';",
                new { command.RequestId }, trans) > 0;
            if (pendingExists)
                throw new ConcurrencyConflictException("A pending offer already exists for this request. Resolve it before making a new offer.");

            const string insertOfferSql = @"
                INSERT INTO RequestOffers (
                    request_id, offered_by_user_id, parent_offer_id, price_amount,
                    proposed_start_utc, proposed_end_utc, scope_description, status, created_at
                )
                VALUES (
                    @RequestId, @OfferedByUserId, NULL, @PriceAmount,
                    @ProposedStartUtc, @ProposedEndUtc, @ScopeDescription, 'Pending', SYSUTCDATETIME()
                );
                SELECT CAST(SCOPE_IDENTITY() AS int);";
            int offerId = await conn.ExecuteScalarAsync<int>(insertOfferSql, command, trans);

            if (reqStatus == RequestStatus.Open)
            {
                await conn.ExecuteAsync(
                    "UPDATE ServiceRequests SET status = 'Negotiating', updated_at = SYSUTCDATETIME() WHERE request_id = @RequestId;",
                    new { command.RequestId }, trans);
            }

            await _messaging.EnsureConversationInTransactionAsync(
                conn, trans, command.RequestId, (int)req.customer_user_id, (int)req.provider_user_id, ct);

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: (int)req.customer_user_id,
                EventType: NotificationEventTypes.OfferReceived,
                Title: $"New offer on Request #{command.RequestId}",
                Description: $"A provider submitted an offer of PKR {command.PriceAmount:N0} for Request #{command.RequestId}.",
                RelatedEntityType: "ServiceRequest",
                RelatedEntityId: command.RequestId,
                DedupeKey: $"offer-created:{offerId}:cust"), ct);

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: (int)req.provider_user_id,
                EventType: NotificationEventTypes.OfferSubmitted,
                Title: $"Offer submitted for Request #{command.RequestId}",
                Description: $"Your offer of PKR {command.PriceAmount:N0} has been sent to the customer.",
                RelatedEntityType: "ServiceRequest",
                RelatedEntityId: command.RequestId,
                DedupeKey: $"offer-created:{offerId}:prov"), ct);

            return offerId;
        }, ct);
    }

    public async Task<int> CounterOfferAsync(CounterOfferCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.ParentOfferId <= 0 || command.OfferedByUserId <= 0 ||
            command.ProposedEndUtc <= command.ProposedStartUtc ||
            command.ProposedStartUtc.Kind != DateTimeKind.Utc ||
            command.ProposedEndUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("A valid UTC counter-offer interval and positive IDs are required.", nameof(command));
        if (command.PriceAmount <= 0)
            throw new ArgumentException("Price amount must be greater than zero.", nameof(command));
        if (string.IsNullOrWhiteSpace(command.ScopeDescription) || command.ScopeDescription.Length > 1000)
            throw new ArgumentException("Scope description is required and cannot exceed 1000 characters.", nameof(command));

        return await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {

            const string lookupSql = @"
                SELECT o.request_id AS RequestId, o.offered_by_user_id AS OfferedByUserId,
                       r.customer_user_id AS CustomerUserId, ps.provider_user_id AS ProviderUserId,
                       ps.provider_service_id AS ProviderServiceId
                FROM RequestOffers o
                INNER JOIN ServiceRequests r ON r.request_id = o.request_id
                INNER JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                WHERE o.offer_id = @OfferId;";
            var lookup = await conn.QuerySingleOrDefaultAsync(lookupSql,
                new { OfferId = command.ParentOfferId }, trans);
            if (lookup is null)
                throw new MarketplaceException("Parent offer not found.");

            if (command.OfferedByUserId == (int)lookup.ProviderUserId)
            {
                const string lockProviderSql = @"
                    SELECT pp.user_id
                    FROM ProviderProfiles pp WITH (UPDLOCK, HOLDLOCK)
                    INNER JOIN AspNetUsers u WITH (UPDLOCK, HOLDLOCK) ON u.Id = pp.user_id
                    WHERE pp.user_id = @ProviderId AND pp.profile_status = 'Active'
                      AND u.IsActive = 1 AND u.EmailConfirmed = 1;";
                var lockedProvider = await conn.ExecuteScalarAsync<int?>(lockProviderSql,
                    new { ProviderId = (int)lookup.ProviderUserId }, trans);
                if (!lockedProvider.HasValue)
                    throw new UnauthorizedAccessException("The provider account or profile is no longer eligible to counter this offer.");

                const string providerEligibilitySql = @"
                    SELECT COUNT(*)
                    FROM ProviderServices ps WITH (UPDLOCK, HOLDLOCK)
                    INNER JOIN ServiceCategories sc WITH (UPDLOCK, HOLDLOCK) ON sc.category_id = ps.category_id
                    WHERE ps.provider_user_id = @ProviderId AND ps.provider_service_id = @ServiceId
                      AND ps.is_active = 1 AND sc.is_active = 1;";
                var eligible = await conn.ExecuteScalarAsync<int>(providerEligibilitySql,
                    new { ProviderId = (int)lookup.ProviderUserId, ServiceId = (int)lookup.ProviderServiceId }, trans);
                if (eligible != 1)
                    throw new UnauthorizedAccessException("The provider service or category is no longer eligible to counter this offer.");
            }

            const string lockSql = @"
                SELECT customer_user_id AS CustomerUserId, status AS RequestStatus
                FROM ServiceRequests WITH (UPDLOCK, HOLDLOCK)
                WHERE request_id = @RequestId;
                SELECT offer_id AS OfferId, request_id AS RequestId,
                       offered_by_user_id AS OfferedByUserId, status AS OfferStatus
                FROM RequestOffers WITH (UPDLOCK, HOLDLOCK)
                WHERE offer_id = @OfferId AND request_id = @RequestId;";
            using var multi = await conn.QueryMultipleAsync(lockSql,
                new { RequestId = (int)lookup.RequestId, OfferId = command.ParentOfferId }, trans);
            var request = await multi.ReadSingleOrDefaultAsync();
            var parent = await multi.ReadSingleOrDefaultAsync();
            if (request is null || parent is null)
                throw new MarketplaceException("Parent offer or request no longer exists.");

            var requestStatus = Enum.Parse<RequestStatus>((string)request.RequestStatus, true);
            if (requestStatus is RequestStatus.Accepted or RequestStatus.Cancelled)
                throw new IllegalTransitionException("ServiceRequest", requestStatus.ToString(), "Negotiating", "Request is already in a terminal state.");

            var offerStatus = Enum.Parse<OfferStatus>((string)parent.OfferStatus, true);
            OfferStateMachine.ValidateTransition(offerStatus, OfferStatus.Countered);

            if (command.OfferedByUserId == (int)parent.OfferedByUserId)
                throw new InvalidOperationException("You cannot counter your own offer. You may withdraw it instead.");
            if (command.OfferedByUserId != (int)request.CustomerUserId &&
                command.OfferedByUserId != (int)lookup.ProviderUserId)
                throw new UnauthorizedAccessException("You are not an authorized participant for this request.");

            const string updateParentSql = @"
                UPDATE RequestOffers
                SET status = 'Countered', resolved_by_user_id = @ActingUserId, resolved_at_utc = SYSUTCDATETIME()
                WHERE offer_id = @ParentOfferId;";
            await conn.ExecuteAsync(updateParentSql,
                new { command.ParentOfferId, ActingUserId = command.OfferedByUserId }, trans);

            const string insertChildSql = @"
                INSERT INTO RequestOffers (
                    request_id, offered_by_user_id, parent_offer_id, price_amount,
                    proposed_start_utc, proposed_end_utc, scope_description, status, created_at
                )
                VALUES (
                    @RequestId, @OfferedByUserId, @ParentOfferId, @PriceAmount,
                    @ProposedStartUtc, @ProposedEndUtc, @ScopeDescription, 'Pending', SYSUTCDATETIME()
                );
                SELECT CAST(SCOPE_IDENTITY() AS int);";
            int counterOfferId = await conn.ExecuteScalarAsync<int>(insertChildSql, new
            {
                RequestId = (int)lookup.RequestId,
                command.OfferedByUserId,
                command.ParentOfferId,
                command.PriceAmount,
                command.ProposedStartUtc,
                command.ProposedEndUtc,
                command.ScopeDescription
            }, trans);

            int reqId = (int)lookup.RequestId;
            int customerUserId = (int)request.CustomerUserId;
            int providerUserId = (int)lookup.ProviderUserId;
            int counterpartyUserId = command.OfferedByUserId == customerUserId ? providerUserId : customerUserId;

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: counterpartyUserId,
                EventType: NotificationEventTypes.CounterOfferReceived,
                Title: $"Counter-offer on Request #{reqId}",
                Description: $"A counter-offer of PKR {command.PriceAmount:N0} was submitted for Request #{reqId}.",
                RelatedEntityType: "ServiceRequest",
                RelatedEntityId: reqId,
                DedupeKey: $"counter-offer:{counterOfferId}:recv"), ct);

            return counterOfferId;
        }, ct);
    }

    public async Task RejectOfferAsync(int offerId, int actingUserId, CancellationToken ct = default)
    {
        await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            var requestId = await conn.ExecuteScalarAsync<int?>(
                "SELECT request_id FROM RequestOffers WHERE offer_id = @OfferId;",
                new { OfferId = offerId }, trans);
            if (!requestId.HasValue)
                throw new MarketplaceException("Offer not found.");

            const string lockSql = @"
                SELECT customer_user_id AS CustomerUserId
                FROM ServiceRequests WITH (UPDLOCK, HOLDLOCK)
                WHERE request_id = @RequestId;
                SELECT offered_by_user_id AS OfferedByUserId, status AS OfferStatus
                FROM RequestOffers WITH (UPDLOCK, HOLDLOCK)
                WHERE offer_id = @OfferId AND request_id = @RequestId;";
            using var multi = await conn.QueryMultipleAsync(lockSql,
                new { RequestId = requestId.Value, OfferId = offerId }, trans);
            var request = await multi.ReadSingleOrDefaultAsync();
            var offer = await multi.ReadSingleOrDefaultAsync();
            if (request is null || offer is null)
                throw new MarketplaceException("Offer or request no longer exists.");

            var status = Enum.Parse<OfferStatus>((string)offer.OfferStatus, true);
            OfferStateMachine.ValidateTransition(status, OfferStatus.Rejected);
            if (actingUserId == (int)offer.OfferedByUserId)
                throw new InvalidOperationException("You cannot reject your own offer. You may withdraw it.");
            if (actingUserId != (int)request.CustomerUserId)
            {
                var providerId = await conn.ExecuteScalarAsync<int>(
                    "SELECT provider_user_id FROM ProviderServices ps JOIN ServiceRequests r ON r.provider_service_id = ps.provider_service_id WHERE r.request_id = @RequestId;",
                    new { RequestId = requestId.Value }, trans);
                if (actingUserId != providerId)
                    throw new UnauthorizedAccessException("You are not a participant in this request.");
            }

            await conn.ExecuteAsync(@"
                UPDATE RequestOffers
                SET status = 'Rejected', resolved_by_user_id = @ActingUserId, resolved_at_utc = SYSUTCDATETIME()
                WHERE offer_id = @OfferId;",
                new { OfferId = offerId, ActingUserId = actingUserId }, trans);
            await conn.ExecuteAsync(@"
                UPDATE ServiceRequests
                SET status = CASE WHEN EXISTS (SELECT 1 FROM RequestOffers WHERE request_id = @RequestId AND status = 'Pending') THEN 'Negotiating' ELSE 'Open' END,
                    updated_at = SYSUTCDATETIME()
                WHERE request_id = @RequestId;",
                new { RequestId = requestId.Value }, trans);

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: (int)offer.OfferedByUserId,
                EventType: NotificationEventTypes.OfferRejected,
                Title: $"Offer declined on Request #{requestId.Value}",
                Description: $"Your offer (#{offerId}) for Request #{requestId.Value} was declined.",
                RelatedEntityType: "ServiceRequest",
                RelatedEntityId: requestId.Value,
                DedupeKey: $"offer-rejected:{offerId}"), ct);
        }, ct);
    }

    public async Task WithdrawOfferAsync(int offerId, int actingUserId, CancellationToken ct = default)
    {
        await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            var requestId = await conn.ExecuteScalarAsync<int?>(
                "SELECT request_id FROM RequestOffers WHERE offer_id = @OfferId;",
                new { OfferId = offerId }, trans);
            if (!requestId.HasValue)
                throw new MarketplaceException("Offer not found.");

            const string lockSql = @"
                SELECT r.request_id, r.customer_user_id AS CustomerUserId, ps.provider_user_id AS ProviderUserId
                FROM ServiceRequests r WITH (UPDLOCK, HOLDLOCK)
                JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                WHERE r.request_id = @RequestId;
                SELECT offered_by_user_id AS OfferedByUserId, status AS OfferStatus
                FROM RequestOffers WITH (UPDLOCK, HOLDLOCK)
                WHERE offer_id = @OfferId AND request_id = @RequestId;";
            using var multi = await conn.QueryMultipleAsync(lockSql,
                new { RequestId = requestId.Value, OfferId = offerId }, trans);
            var request = await multi.ReadSingleOrDefaultAsync();
            var offer = await multi.ReadSingleOrDefaultAsync();
            if (request is null || offer is null)
                throw new MarketplaceException("Offer or request no longer exists.");

            var status = Enum.Parse<OfferStatus>((string)offer.OfferStatus, true);
            OfferStateMachine.ValidateTransition(status, OfferStatus.Withdrawn);
            if (actingUserId != (int)offer.OfferedByUserId)
                throw new UnauthorizedAccessException("Only the creator of an offer can withdraw it.");

            await conn.ExecuteAsync(@"
                UPDATE RequestOffers
                SET status = 'Withdrawn', resolved_by_user_id = @ActingUserId, resolved_at_utc = SYSUTCDATETIME()
                WHERE offer_id = @OfferId;",
                new { OfferId = offerId, ActingUserId = actingUserId }, trans);
            await conn.ExecuteAsync(@"
                UPDATE ServiceRequests
                SET status = CASE WHEN EXISTS (SELECT 1 FROM RequestOffers WHERE request_id = @RequestId AND status = 'Pending') THEN 'Negotiating' ELSE 'Open' END,
                    updated_at = SYSUTCDATETIME()
                WHERE request_id = @RequestId;",
                new { RequestId = requestId.Value }, trans);

            int counterpartyId = actingUserId == (int)request.CustomerUserId
                ? (int)request.ProviderUserId
                : (int)request.CustomerUserId;

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: counterpartyId,
                EventType: NotificationEventTypes.OfferWithdrawn,
                Title: $"Offer withdrawn on Request #{requestId.Value}",
                Description: $"Offer #{offerId} for Request #{requestId.Value} was withdrawn.",
                RelatedEntityType: "ServiceRequest",
                RelatedEntityId: requestId.Value,
                DedupeKey: $"offer-withdrawn:{offerId}"), ct);
        }, ct);
    }

    #endregion

    #region Concurrency Locking Pattern for Accepting Offers

    public async Task<int> AcceptOfferAsync(int offerId, int actingUserId, CancellationToken ct = default)
    {
        return await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {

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

            const string lockProviderSql = @"
                SELECT pp.user_id
                FROM ProviderProfiles pp WITH (UPDLOCK, HOLDLOCK)
                INNER JOIN AspNetUsers u WITH (UPDLOCK, HOLDLOCK) ON u.Id = pp.user_id
                WHERE pp.user_id = @ProviderId
                  AND pp.profile_status = 'Active'
                  AND u.IsActive = 1
                  AND u.EmailConfirmed = 1;
            ";
            var lockedProviderId = await conn.ExecuteScalarAsync<int?>(lockProviderSql, new { ProviderId = providerId }, trans);
            if (!lockedProviderId.HasValue)
            {
                throw new UnauthorizedAccessException("The provider account or profile is no longer eligible to accept bookings.");
            }

            const string serviceEligibilitySql = @"
                SELECT COUNT(*)
                FROM ServiceRequests r
                INNER JOIN ProviderServices ps WITH (UPDLOCK, HOLDLOCK) ON ps.provider_service_id = r.provider_service_id
                INNER JOIN ServiceCategories sc WITH (UPDLOCK, HOLDLOCK) ON sc.category_id = ps.category_id
                WHERE r.request_id = @RequestId
                  AND ps.provider_user_id = @ProviderId
                  AND ps.is_active = 1
                  AND sc.is_active = 1;
            ";
            if (await conn.ExecuteScalarAsync<int>(serviceEligibilitySql,
                new { RequestId = requestId, ProviderId = providerId }, trans) != 1)
                throw new ConcurrencyConflictException("The provider service or category is no longer active.");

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
            DateTime proposedStartUtc = DateTime.SpecifyKind(offerRow.ProposedStartUtc, DateTimeKind.Utc);
            DateTime proposedEndUtc = DateTime.SpecifyKind(offerRow.ProposedEndUtc, DateTimeKind.Utc);
            if (proposedStartUtc >= proposedEndUtc)
                throw new IllegalTransitionException("Offer", "Invalid", "Accepted", "The offer contains an invalid booking interval.");

            if (actingUserId == offeredByUserId)
            {
                throw new InvalidOperationException("You cannot accept your own offer.");
            }

            if (actingUserId != customerUserId && actingUserId != providerId)
            {
                throw new UnauthorizedAccessException("You are not an authorized participant in this request.");
            }

            var activeCustomer = await conn.ExecuteScalarAsync<int>(@"
                SELECT COUNT(*)
                FROM AspNetUsers WITH (UPDLOCK, HOLDLOCK)
                WHERE Id = @CustomerUserId AND IsActive = 1 AND EmailConfirmed = 1;",
                new { CustomerUserId = customerUserId }, trans);
            if (activeCustomer != 1)
                throw new UnauthorizedAccessException("The customer account is no longer active and verified.");

            if (!await IsProviderAvailableForIntervalAsync(conn, trans, providerId, proposedStartUtc, proposedEndUtc))
                throw new ConcurrencyConflictException("The requested booking interval is no longer covered by provider availability.");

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

            const string acceptCommitSql = @"
                -- 1. Update the accepted offer
                UPDATE RequestOffers
                SET status = 'Accepted', resolved_by_user_id = @ActingUserId, resolved_at_utc = SYSUTCDATETIME()
                WHERE offer_id = @OfferId;

                -- 2. Insert Job
                INSERT INTO Jobs (request_id, accepted_offer_id, status, created_at, updated_at)
                VALUES (@RequestId, @OfferId, 'Accepted', SYSUTCDATETIME(), SYSUTCDATETIME());
                DECLARE @JobId INT = SCOPE_IDENTITY();

                -- 2b. Save immutable accepted-job destination snapshot if 008 table is provisioned
                IF OBJECT_ID(N'dbo.JobDestinationSnapshots', N'U') IS NOT NULL
                BEGIN
                    INSERT INTO JobDestinationSnapshots (
                        job_id, request_id, location_label, address_text, latitude, longitude, location_source, confirmed_at_utc
                    )
                    SELECT @JobId, r.request_id, r.location_label, r.address_text, r.latitude, r.longitude, r.location_source, SYSUTCDATETIME()
                    FROM ServiceRequests r
                    WHERE r.request_id = @RequestId;
                END;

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

            await _messaging.LinkConversationToJobInTransactionAsync(
                conn, trans, requestId, jobId, customerUserId, providerId, ct);

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: offeredByUserId,
                EventType: NotificationEventTypes.OfferAccepted,
                Title: $"Offer accepted — Job #{jobId}",
                Description: $"Your offer for Request #{requestId} was accepted. Job #{jobId} is now scheduled.",
                RelatedEntityType: "Job",
                RelatedEntityId: jobId,
                DedupeKey: $"job-created:{jobId}:offerer"), ct);

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: actingUserId,
                EventType: NotificationEventTypes.JobCreated,
                Title: $"Booking confirmed — Job #{jobId}",
                Description: $"Job #{jobId} has been created from Request #{requestId}.",
                RelatedEntityType: "Job",
                RelatedEntityId: jobId,
                DedupeKey: $"job-created:{jobId}:accepter"), ct);

            var adminIds = await _notifications.GetAdminUserIdsAsync(conn, trans, ct);
            foreach (int adminId in adminIds)
            {
                await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                    RecipientUserId: adminId,
                    EventType: NotificationEventTypes.JobCreatedAdmin,
                    Title: $"Job #{jobId} created",
                    Description: $"Offer #{offerId} on Request #{requestId} was accepted, creating Job #{jobId}.",
                    RelatedEntityType: "Job",
                    RelatedEntityId: jobId,
                    DedupeKey: $"job-created:{jobId}:admin:{adminId}"), ct);
            }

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

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: (int)job.customer_user_id,
                EventType: NotificationEventTypes.JobStarted,
                Title: $"Job #{jobId} started",
                Description: $"Your provider has started work on Job #{jobId}.",
                RelatedEntityType: "Job",
                RelatedEntityId: jobId,
                DedupeKey: $"job-started:{jobId}"), ct);
        }, ct);
    }

    public async Task CompleteJobAsync(int jobId, int providerUserId, CancellationToken ct = default)
    {
        await ExecuteWithDeadlockRetryAsync(async (conn, trans) =>
        {
            const string lockSql = @"
                SELECT j.job_id, j.request_id, j.status, r.customer_user_id, ps.provider_user_id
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

            await _messaging.ClearConversationForCompletedJobInTransactionAsync(
                conn, trans, jobId, (int)job.request_id, ct);

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: (int)job.customer_user_id,
                EventType: NotificationEventTypes.JobCompleted,
                Title: $"Job #{jobId} completed",
                Description: $"Job #{jobId} is complete. Chat history has been cleared and you can now leave a review.",
                RelatedEntityType: "Job",
                RelatedEntityId: jobId,
                DedupeKey: $"job-completed:{jobId}:cust"), ct);

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: (int)job.provider_user_id,
                EventType: NotificationEventTypes.JobCompleted,
                Title: $"Job #{jobId} completed",
                Description: $"Job #{jobId} has been marked complete and the conversation has been cleared.",
                RelatedEntityType: "Job",
                RelatedEntityId: jobId,
                DedupeKey: $"job-completed:{jobId}:prov"), ct);

            var adminIds = await _notifications.GetAdminUserIdsAsync(conn, trans, ct);
            foreach (int adminId in adminIds)
            {
                await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                    RecipientUserId: adminId,
                    EventType: NotificationEventTypes.JobCompletedAdmin,
                    Title: $"Job #{jobId} completed",
                    Description: $"Job #{jobId} reached terminal Completed status.",
                    RelatedEntityType: "Job",
                    RelatedEntityId: jobId,
                    DedupeKey: $"job-completed:{jobId}:admin:{adminId}"), ct);
            }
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

            int counterpartyId = actingUserId == (int)job.customer_user_id
                ? (int)job.provider_user_id
                : (int)job.customer_user_id;

            await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                RecipientUserId: counterpartyId,
                EventType: NotificationEventTypes.JobCancelled,
                Title: $"Job #{jobId} cancelled",
                Description: $"Job #{jobId} was cancelled.",
                RelatedEntityType: "Job",
                RelatedEntityId: jobId,
                DedupeKey: $"job-cancelled:{jobId}:counterparty"), ct);

            var adminIds = await _notifications.GetAdminUserIdsAsync(conn, trans, ct);
            foreach (int adminId in adminIds)
            {
                await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                    RecipientUserId: adminId,
                    EventType: NotificationEventTypes.JobCancelled,
                    Title: $"Job #{jobId} cancelled",
                    Description: $"Job #{jobId} was cancelled by User #{actingUserId}.",
                    RelatedEntityType: "Job",
                    RelatedEntityId: jobId,
                    DedupeKey: $"job-cancelled:{jobId}:admin:{adminId}"), ct);
            }
        }, ct);
    }

    #endregion

    private static async Task<bool> IsProviderAvailableForIntervalAsync(
        SqlConnection connection, SqlTransaction transaction, int providerId,
        DateTime startUtc, DateTime endUtc)
    {

        var rules = (await connection.QueryAsync<WeeklyAvailabilityRow>(@"
            SELECT CAST(day_of_week AS int) AS DayOfWeek,
                   CAST(start_minute AS int) AS StartMinute,
                   CAST(end_minute AS int) AS EndMinute
            FROM dbo.ProviderAvailabilityRules WITH (UPDLOCK, HOLDLOCK)
            WHERE provider_user_id = @ProviderId;",
            new { ProviderId = providerId }, transaction)).AsList();
        var exceptions = (await connection.QueryAsync<AvailabilityExceptionRow>(@"
            SELECT starts_at_utc AS StartsAtUtc, ends_at_utc AS EndsAtUtc, is_available AS IsAvailable
            FROM dbo.ProviderAvailabilityExceptions WITH (UPDLOCK, HOLDLOCK)
            WHERE provider_user_id = @ProviderId
              AND ends_at_utc > @StartUtc AND starts_at_utc < @EndUtc;",
            new { ProviderId = providerId, StartUtc = startUtc, EndUtc = endUtc }, transaction)).AsList();

        var positive = new List<(DateTime Start, DateTime End)>();
        var blocked = new List<(DateTime Start, DateTime End)>();
        var offset = TimeSpan.FromHours(5);
        var localStart = startUtc.Add(offset);
        var localEnd = endUtc.Add(offset);
        var lastDate = localEnd.TimeOfDay == TimeSpan.Zero ? localEnd.Date.AddDays(-1) : localEnd.Date;
        for (var date = localStart.Date; date <= lastDate; date = date.AddDays(1))
        {
            foreach (var rule in rules.Where(r => r.DayOfWeek == (int)date.DayOfWeek))
            {
                if (rule.StartMinute < 0 || rule.StartMinute >= rule.EndMinute || rule.EndMinute > 1440)
                    return false;
                var windowStart = date.AddMinutes(rule.StartMinute).Subtract(offset);
                var windowEnd = date.AddMinutes(rule.EndMinute).Subtract(offset);
                AddClipped(positive, windowStart, windowEnd, startUtc, endUtc);
            }
        }
        foreach (var exception in exceptions)
        {
            var exceptionStart = DateTime.SpecifyKind(exception.StartsAtUtc, DateTimeKind.Utc);
            var exceptionEnd = DateTime.SpecifyKind(exception.EndsAtUtc, DateTimeKind.Utc);
            if (exceptionStart >= exceptionEnd) return false;
            if (exception.IsAvailable) AddClipped(positive, exceptionStart, exceptionEnd, startUtc, endUtc);
            else AddClipped(blocked, exceptionStart, exceptionEnd, startUtc, endUtc);
        }

        var mergedPositive = MergeIntervals(positive);
        var mergedBlocked = MergeIntervals(blocked);
        var effective = new List<(DateTime Start, DateTime End)>();
        foreach (var window in mergedPositive)
        {
            var cursor = window.Start;
            foreach (var block in mergedBlocked)
            {
                if (block.End <= cursor || block.Start >= window.End) continue;
                if (block.Start > cursor) effective.Add((cursor, block.Start));
                if (block.End > cursor) cursor = block.End;
                if (cursor >= window.End) break;
            }
            if (cursor < window.End) effective.Add((cursor, window.End));
        }
        return effective.Any(interval => interval.Start <= startUtc && interval.End >= endUtc);
    }

    private static void AddClipped(List<(DateTime Start, DateTime End)> target,
        DateTime candidateStart, DateTime candidateEnd, DateTime rangeStart, DateTime rangeEnd)
    {
        var start = candidateStart > rangeStart ? candidateStart : rangeStart;
        var end = candidateEnd < rangeEnd ? candidateEnd : rangeEnd;
        if (start < end) target.Add((start, end));
    }

    private static List<(DateTime Start, DateTime End)> MergeIntervals(List<(DateTime Start, DateTime End)> intervals)
    {
        intervals.Sort((a, b) => a.Start.CompareTo(b.Start));
        var merged = new List<(DateTime Start, DateTime End)>();
        foreach (var item in intervals)
        {
            if (merged.Count == 0 || item.Start > merged[^1].End) merged.Add(item);
            else if (item.End > merged[^1].End) merged[^1] = (merged[^1].Start, item.End);
        }
        return merged;
    }

    private sealed class WeeklyAvailabilityRow
    {
        public int DayOfWeek { get; set; }
        public int StartMinute { get; set; }
        public int EndMinute { get; set; }
    }

    private sealed class AvailabilityExceptionRow
    {
        public DateTime StartsAtUtc { get; set; }
        public DateTime EndsAtUtc { get; set; }
        public bool IsAvailable { get; set; }
    }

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
            catch (SqlException ex) when (ex.Number == 1205)
            {
                await trans.RollbackAsync(ct);
                if (attempt >= MaxDeadlockRetries)
                {
                    throw new ConcurrencyConflictException($"Transaction failed due to concurrent deadlocks after {attempt} attempts.", ex);
                }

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
            r.JobStatus != null ? Enum.Parse<JobStatus>(r.JobStatus, true) : null,
            r.ConversationId,
            r.ConversationStatus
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
        public int? ConversationId { get; set; }
        public string? ConversationStatus { get; set; }
        public bool HasReview { get; set; }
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
        public int? ConversationId { get; set; }
        public string? ConversationStatus { get; set; }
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

// Executes transactional marketplace workflows including self-booking prevention and provider lookup for jobs.
