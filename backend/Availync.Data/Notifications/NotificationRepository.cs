using Dapper;
using Availync.Data.Marketplace;
using Microsoft.Data.SqlClient;

namespace Availync.Data.Notifications;

public sealed class NotificationRepository : INotificationRepository
{
    private readonly ISqlConnectionFactory _connectionFactory;

    public NotificationRepository(ISqlConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
    }

    public async Task<int?> CreateInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        CreateNotificationCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(command);

        if (command.RecipientUserId <= 0)
            throw new ArgumentException("RecipientUserId must be positive.", nameof(command));
        if (string.IsNullOrWhiteSpace(command.EventType))
            throw new ArgumentException("EventType is required.", nameof(command));
        if (string.IsNullOrWhiteSpace(command.Title))
            throw new ArgumentException("Title is required.", nameof(command));
        if (string.IsNullOrWhiteSpace(command.Description))
            throw new ArgumentException("Description is required.", nameof(command));

        bool isEssential = command.IsEssential ||
            NotificationEventTypes.IsEssentialSecurityOrModeration(command.EventType);

        if (!isEssential)
        {
            const string prefSql = @"
                SELECT in_app_enabled AS InAppEnabled,
                       request_updates_enabled AS RequestUpdatesEnabled,
                       offer_updates_enabled AS OfferUpdatesEnabled,
                       job_updates_enabled AS JobUpdatesEnabled,
                       message_alerts_enabled AS MessageAlertsEnabled,
                       review_alerts_enabled AS ReviewAlertsEnabled
                FROM NotificationPreferences
                WHERE user_id = @UserId;";
            var pref = await connection.QuerySingleOrDefaultAsync<PrefRow>(
                new CommandDefinition(prefSql, new { UserId = command.RecipientUserId }, transaction, cancellationToken: ct));

            if (pref != null && !IsAllowedByPreferences(pref, command.EventType))
            {
                return null;
            }
        }

        if (!string.IsNullOrWhiteSpace(command.DedupeKey))
        {
            const string dedupeCheckSql = @"
                SELECT notification_id
                FROM Notifications WITH (UPDLOCK, HOLDLOCK)
                WHERE recipient_user_id = @RecipientUserId AND dedupe_key = @DedupeKey;";
            var existingId = await connection.ExecuteScalarAsync<int?>(
                new CommandDefinition(dedupeCheckSql, new
                {
                    command.RecipientUserId,
                    DedupeKey = command.DedupeKey.Trim()
                }, transaction, cancellationToken: ct));

            if (existingId.HasValue)
            {
                return existingId.Value;
            }
        }

        string safeTitle = command.Title.Trim();
        if (safeTitle.Length > 200) safeTitle = safeTitle[..200];

        string safeDesc = command.Description.Trim();
        if (safeDesc.Length > 600) safeDesc = safeDesc[..600];

        const string insertSql = @"
            INSERT INTO Notifications (
                recipient_user_id, event_type, title, description,
                related_entity_type, related_entity_id, dedupe_key, is_read, created_at_utc
            )
            VALUES (
                @RecipientUserId, @EventType, @Title, @Description,
                @RelatedEntityType, @RelatedEntityId, @DedupeKey, 0, SYSUTCDATETIME()
            );
            DECLARE @NotificationId INT = CAST(SCOPE_IDENTITY() AS int);

            INSERT INTO NotificationOutbox (
                notification_id, recipient_user_id, event_type, status, retry_count, max_retries, next_attempt_utc, created_at_utc
            )
            VALUES (
                @NotificationId, @RecipientUserId, @EventType, 'Pending', 0, 5, SYSUTCDATETIME(), SYSUTCDATETIME()
            );

            SELECT @NotificationId;";

        int notificationId = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(insertSql, new
            {
                command.RecipientUserId,
                command.EventType,
                Title = safeTitle,
                Description = safeDesc,
                command.RelatedEntityType,
                command.RelatedEntityId,
                DedupeKey = string.IsNullOrWhiteSpace(command.DedupeKey) ? null : command.DedupeKey.Trim()
            }, transaction, cancellationToken: ct));

        return notificationId;
    }

    public async Task<int?> CreateAsync(CreateNotificationCommand command, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            var id = await CreateInTransactionAsync(conn, trans, command, ct);
            await trans.CommitAsync(ct);
            return id;
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<IReadOnlyList<int>> GetAdminUserIdsAsync(
        SqlConnection connection,
        SqlTransaction? transaction = null,
        CancellationToken ct = default)
    {
        const string sql = @"
            SELECT DISTINCT u.Id
            FROM AspNetUsers u
            INNER JOIN AspNetUserRoles ur ON ur.UserId = u.Id
            INNER JOIN AspNetRoles r ON r.Id = ur.RoleId
            WHERE r.NormalizedName = 'ADMIN' AND u.IsActive = 1;";

        var rows = await connection.QueryAsync<int>(
            new CommandDefinition(sql, transaction: transaction, cancellationToken: ct));
        return rows.AsList();
    }

    public async Task<IReadOnlyList<int>> GetAdminUserIdsAsync(CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        return await GetAdminUserIdsAsync(conn, null, ct);
    }

    public async Task<PagedResult<NotificationDto>> GetNotificationsAsync(
        int userId,
        bool? unreadOnly = null,
        string? eventType = null,
        int page = 1,
        int pageSize = 20,
        string? role = null,
        CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, 100_000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        int offset = (page - 1) * pageSize;
        string? normalizedType = string.IsNullOrWhiteSpace(eventType) ? null : eventType.Trim();
        string? normalizedRole = NormalizeRole(role);
        string roleWhere = BuildRoleWhereClause(normalizedRole);

        string sql = $@"
            SELECT COUNT(*)
            FROM Notifications n
            {AudienceApplySql}
            WHERE n.recipient_user_id = @UserId
              AND (n.expires_at_utc IS NULL OR n.expires_at_utc > SYSUTCDATETIME())
              AND (@UnreadOnly IS NULL OR n.is_read = CASE WHEN @UnreadOnly = 1 THEN 0 ELSE n.is_read END)
              AND (@EventType IS NULL OR n.event_type = @EventType)
              {roleWhere};

            SELECT
                n.notification_id AS NotificationId,
                n.recipient_user_id AS RecipientUserId,
                n.event_type AS EventType,
                n.title AS Title,
                n.description AS Description,
                n.related_entity_type AS RelatedEntityType,
                n.related_entity_id AS RelatedEntityId,
                n.is_read AS IsRead,
                n.created_at_utc AS CreatedAtUtc,
                n.read_at_utc AS ReadAtUtc,
                n.expires_at_utc AS ExpiresAtUtc,
                aud.Audience AS Audience
            FROM Notifications n
            {AudienceApplySql}
            WHERE n.recipient_user_id = @UserId
              AND (n.expires_at_utc IS NULL OR n.expires_at_utc > SYSUTCDATETIME())
              AND (@UnreadOnly IS NULL OR n.is_read = CASE WHEN @UnreadOnly = 1 THEN 0 ELSE n.is_read END)
              AND (@EventType IS NULL OR n.event_type = @EventType)
              {roleWhere}
            ORDER BY n.created_at_utc DESC, n.notification_id DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        using var multi = await conn.QueryMultipleAsync(
            new CommandDefinition(sql, new
            {
                UserId = userId,
                UnreadOnly = unreadOnly,
                EventType = normalizedType,
                Offset = offset,
                PageSize = pageSize
            }, cancellationToken: ct));

        int totalCount = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<NotificationDto>()).AsList();
        return new PagedResult<NotificationDto>(items, totalCount, page, pageSize);
    }

    public async Task<int> GetUnreadCountAsync(int userId, string? role = null, CancellationToken ct = default)
    {
        string roleWhere = BuildRoleWhereClause(NormalizeRole(role));
        string sql = $@"
            SELECT COUNT(*)
            FROM Notifications n
            {AudienceApplySql}
            WHERE n.recipient_user_id = @UserId
              AND n.is_read = 0
              AND (n.expires_at_utc IS NULL OR n.expires_at_utc > SYSUTCDATETIME())
              {roleWhere};";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        return await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: ct));
    }

    public async Task<bool> MarkAsReadAsync(int notificationId, int userId, CancellationToken ct = default)
    {
        const string sql = @"
            UPDATE Notifications
            SET is_read = 1,
                read_at_utc = COALESCE(read_at_utc, SYSUTCDATETIME())
            WHERE notification_id = @NotificationId
              AND recipient_user_id = @UserId;";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        int affected = await conn.ExecuteAsync(
            new CommandDefinition(sql, new { NotificationId = notificationId, UserId = userId }, cancellationToken: ct));
        return affected > 0;
    }

    public async Task<int> MarkAllAsReadAsync(int userId, string? role = null, CancellationToken ct = default)
    {
        string roleWhere = BuildRoleWhereClause(NormalizeRole(role));
        string sql = $@"
            UPDATE n
            SET n.is_read = 1,
                n.read_at_utc = SYSUTCDATETIME()
            FROM Notifications n
            {AudienceApplySql}
            WHERE n.recipient_user_id = @UserId
              AND n.is_read = 0
              AND (n.expires_at_utc IS NULL OR n.expires_at_utc > SYSUTCDATETIME())
              {roleWhere};";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        return await conn.ExecuteAsync(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: ct));
    }

    public async Task<bool> DeleteAsync(int notificationId, int userId, CancellationToken ct = default)
    {
        const string unlinkDeliverySql = @"
            UPDATE AdminAnnouncementDeliveries
            SET notification_id = NULL
            WHERE notification_id = @NotificationId
              AND recipient_user_id = @UserId;";

        const string sql = @"
            DELETE FROM Notifications
            WHERE notification_id = @NotificationId
              AND recipient_user_id = @UserId;";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            await conn.ExecuteAsync(
                new CommandDefinition(unlinkDeliverySql, new { NotificationId = notificationId, UserId = userId }, trans, cancellationToken: ct));

            int affected = await conn.ExecuteAsync(
                new CommandDefinition(sql, new { NotificationId = notificationId, UserId = userId }, trans, cancellationToken: ct));
            await trans.CommitAsync(ct);
            return affected > 0;
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<int> DeleteAllAsync(int userId, string? role = null, CancellationToken ct = default)
    {
        string? normalizedRole = NormalizeRole(role);
        string roleWhere = BuildRoleWhereClause(normalizedRole);

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            if (normalizedRole == null)
            {
                const string unlinkDeliveriesSql = @"
                    UPDATE AdminAnnouncementDeliveries
                    SET notification_id = NULL
                    WHERE recipient_user_id = @UserId
                      AND notification_id IS NOT NULL;";
                await conn.ExecuteAsync(
                    new CommandDefinition(unlinkDeliveriesSql, new { UserId = userId }, trans, cancellationToken: ct));

                const string outboxSql = @"
                    DELETE FROM NotificationOutbox
                    WHERE recipient_user_id = @UserId;";
                await conn.ExecuteAsync(
                    new CommandDefinition(outboxSql, new { UserId = userId }, trans, cancellationToken: ct));

                const string deleteSql = @"
                    DELETE FROM Notifications
                    WHERE recipient_user_id = @UserId;";
                int affectedAll = await conn.ExecuteAsync(
                    new CommandDefinition(deleteSql, new { UserId = userId }, trans, cancellationToken: ct));
                await trans.CommitAsync(ct);
                return affectedAll;
            }

            string unlinkScopedDeliveriesSql = $@"
                UPDATE d
                SET d.notification_id = NULL
                FROM AdminAnnouncementDeliveries d
                INNER JOIN Notifications n ON n.notification_id = d.notification_id
                {AudienceApplySql}
                WHERE n.recipient_user_id = @UserId
                  {roleWhere};";
            await conn.ExecuteAsync(
                new CommandDefinition(unlinkScopedDeliveriesSql, new { UserId = userId }, trans, cancellationToken: ct));

            string outboxScopedSql = $@"
                DELETE o
                FROM NotificationOutbox o
                INNER JOIN Notifications n ON n.notification_id = o.notification_id
                {AudienceApplySql}
                WHERE n.recipient_user_id = @UserId
                  {roleWhere};";
            await conn.ExecuteAsync(
                new CommandDefinition(outboxScopedSql, new { UserId = userId }, trans, cancellationToken: ct));

            string deleteScopedSql = $@"
                DELETE n
                FROM Notifications n
                {AudienceApplySql}
                WHERE n.recipient_user_id = @UserId
                  {roleWhere};";
            int affected = await conn.ExecuteAsync(
                new CommandDefinition(deleteScopedSql, new { UserId = userId }, trans, cancellationToken: ct));
            await trans.CommitAsync(ct);
            return affected;
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    private static string? NormalizeRole(string? role) =>
        role?.Trim().ToLowerInvariant() switch
        {
            "customer" => "customer",
            "provider" => "provider",
            null or "" => null,
            _ => throw new ArgumentException("Role filter must be 'customer' or 'provider'.", nameof(role))
        };

    private static string BuildRoleWhereClause(string? normalizedRole) =>
        normalizedRole switch
        {
            "customer" => "AND aud.Audience IN ('customer', 'account')",
            "provider" => "AND aud.Audience IN ('provider', 'account')",
            _ => string.Empty
        };

    private const string AudienceApplySql = @"
            OUTER APPLY (
                SELECT CASE
                    WHEN n.event_type IN ('RequestCreatedAdmin', 'JobCreatedAdmin', 'JobCompletedAdmin', 'ConversationReported')
                        THEN 'admin'
                    WHEN n.dedupe_key LIKE '%:admin:%'
                        THEN 'admin'
                    WHEN n.event_type IN ('NewRequestOpportunity', 'OfferSubmitted', 'FinalOfferSubmitted', 'ReviewReceived', 'ReviewModerated', 'ProviderStatusChanged')
                        THEN 'provider'
                    WHEN n.event_type IN ('RequestCreated', 'OfferReceived', 'FinalOfferReceived', 'InspectionProposed', 'InspectionStarted', 'JobStarted')
                        THEN 'customer'
                    WHEN n.dedupe_key LIKE '%:prov'
                        THEN 'provider'
                    WHEN n.dedupe_key LIKE '%:cust'
                        THEN 'customer'
                    WHEN n.related_entity_type = 'Inspection' AND n.related_entity_id IS NOT NULL THEN
                        CASE
                            WHEN EXISTS (
                                SELECT 1 FROM dbo.ServiceInspections si
                                WHERE si.inspection_id = n.related_entity_id AND si.provider_user_id = n.recipient_user_id
                            ) THEN 'provider'
                            WHEN EXISTS (
                                SELECT 1 FROM dbo.ServiceInspections si
                                WHERE si.inspection_id = n.related_entity_id AND si.customer_user_id = n.recipient_user_id
                            ) THEN 'customer'
                            ELSE 'account'
                        END
                    WHEN n.related_entity_type = 'ServiceRequest' AND n.related_entity_id IS NOT NULL THEN
                        CASE
                            WHEN EXISTS (
                                SELECT 1 FROM dbo.ServiceRequests sr
                                INNER JOIN dbo.ProviderServices ps ON ps.provider_service_id = sr.provider_service_id
                                WHERE sr.request_id = n.related_entity_id AND ps.provider_user_id = n.recipient_user_id
                            ) THEN 'provider'
                            WHEN EXISTS (
                                SELECT 1 FROM dbo.ServiceRequests sr
                                WHERE sr.request_id = n.related_entity_id AND sr.customer_user_id = n.recipient_user_id
                            ) THEN 'customer'
                            ELSE 'account'
                        END
                    WHEN n.related_entity_type = 'Job' AND n.related_entity_id IS NOT NULL THEN
                        CASE
                            WHEN EXISTS (
                                SELECT 1 FROM dbo.Jobs j
                                INNER JOIN dbo.ServiceRequests sr ON sr.request_id = j.request_id
                                INNER JOIN dbo.ProviderServices ps ON ps.provider_service_id = sr.provider_service_id
                                WHERE j.job_id = n.related_entity_id AND ps.provider_user_id = n.recipient_user_id
                            ) THEN 'provider'
                            WHEN EXISTS (
                                SELECT 1 FROM dbo.Jobs j
                                INNER JOIN dbo.ServiceRequests sr ON sr.request_id = j.request_id
                                WHERE j.job_id = n.related_entity_id AND sr.customer_user_id = n.recipient_user_id
                            ) THEN 'customer'
                            ELSE 'account'
                        END
                    WHEN n.related_entity_type = 'Conversation' AND n.related_entity_id IS NOT NULL THEN
                        CASE
                            WHEN EXISTS (
                                SELECT 1 FROM dbo.Conversations c
                                WHERE c.conversation_id = n.related_entity_id AND c.provider_user_id = n.recipient_user_id
                            ) THEN 'provider'
                            WHEN EXISTS (
                                SELECT 1 FROM dbo.Conversations c
                                WHERE c.conversation_id = n.related_entity_id AND c.customer_user_id = n.recipient_user_id
                            ) THEN 'customer'
                            ELSE 'account'
                        END
                    ELSE 'account'
                END AS Audience
            ) aud";

    public async Task<NotificationPreferencesDto> GetPreferencesAsync(int userId, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT user_id AS UserId,
                   in_app_enabled AS InAppEnabled,
                   request_updates_enabled AS RequestUpdatesEnabled,
                   offer_updates_enabled AS OfferUpdatesEnabled,
                   job_updates_enabled AS JobUpdatesEnabled,
                   message_alerts_enabled AS MessageAlertsEnabled,
                   review_alerts_enabled AS ReviewAlertsEnabled,
                   updated_at_utc AS UpdatedAtUtc
            FROM NotificationPreferences
            WHERE user_id = @UserId;";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<NotificationPreferencesDto>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: ct));

        return row ?? new NotificationPreferencesDto(
            userId,
            InAppEnabled: true,
            RequestUpdatesEnabled: true,
            OfferUpdatesEnabled: true,
            JobUpdatesEnabled: true,
            MessageAlertsEnabled: true,
            ReviewAlertsEnabled: true,
            UpdatedAtUtc: DateTime.UtcNow);
    }

    public async Task<NotificationPreferencesDto> UpdatePreferencesAsync(
        int userId,
        UpdateNotificationPreferencesCommand command,
        CancellationToken ct = default)
    {
        const string sql = @"
            MERGE NotificationPreferences AS target
            USING (SELECT @UserId AS user_id) AS src
            ON target.user_id = src.user_id
            WHEN MATCHED THEN
                UPDATE SET
                    in_app_enabled = @InAppEnabled,
                    request_updates_enabled = @RequestUpdatesEnabled,
                    offer_updates_enabled = @OfferUpdatesEnabled,
                    job_updates_enabled = @JobUpdatesEnabled,
                    message_alerts_enabled = @MessageAlertsEnabled,
                    review_alerts_enabled = @ReviewAlertsEnabled,
                    updated_at_utc = SYSUTCDATETIME()
            WHEN NOT MATCHED THEN
                INSERT (user_id, in_app_enabled, request_updates_enabled, offer_updates_enabled, job_updates_enabled, message_alerts_enabled, review_alerts_enabled, updated_at_utc)
                VALUES (@UserId, @InAppEnabled, @RequestUpdatesEnabled, @OfferUpdatesEnabled, @JobUpdatesEnabled, @MessageAlertsEnabled, @ReviewAlertsEnabled, SYSUTCDATETIME());

            SELECT user_id AS UserId,
                   in_app_enabled AS InAppEnabled,
                   request_updates_enabled AS RequestUpdatesEnabled,
                   offer_updates_enabled AS OfferUpdatesEnabled,
                   job_updates_enabled AS JobUpdatesEnabled,
                   message_alerts_enabled AS MessageAlertsEnabled,
                   review_alerts_enabled AS ReviewAlertsEnabled,
                   updated_at_utc AS UpdatedAtUtc
            FROM NotificationPreferences
            WHERE user_id = @UserId;";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        return await conn.QuerySingleAsync<NotificationPreferencesDto>(
            new CommandDefinition(sql, new
            {
                UserId = userId,
                command.InAppEnabled,
                command.RequestUpdatesEnabled,
                command.OfferUpdatesEnabled,
                command.JobUpdatesEnabled,
                command.MessageAlertsEnabled,
                command.ReviewAlertsEnabled
            }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<OutboxDispatchItem>> ClaimPendingOutboxBatchAsync(
        int batchSize = 50,
        CancellationToken ct = default)
    {
        batchSize = Math.Clamp(batchSize, 1, 200);

        const string sql = @"
            ;WITH cte AS (
                SELECT TOP (@BatchSize) outbox_id
                FROM NotificationOutbox WITH (READPAST, UPDLOCK, ROWLOCK)
                WHERE status = 'Pending'
                  AND next_attempt_utc <= SYSUTCDATETIME()
                ORDER BY next_attempt_utc ASC, outbox_id ASC
            )
            UPDATE o
            SET status = 'Processing'
            OUTPUT
                inserted.outbox_id AS OutboxId,
                inserted.notification_id AS NotificationId,
                inserted.recipient_user_id AS RecipientUserId,
                inserted.event_type AS EventType,
                n.title AS Title,
                n.description AS Description,
                n.related_entity_type AS RelatedEntityType,
                n.related_entity_id AS RelatedEntityId,
                n.created_at_utc AS CreatedAtUtc,
                inserted.retry_count AS RetryCount,
                inserted.max_retries AS MaxRetries
            FROM NotificationOutbox o
            INNER JOIN cte ON cte.outbox_id = o.outbox_id
            INNER JOIN Notifications n ON n.notification_id = o.notification_id;";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct);
        try
        {
            var items = await conn.QueryAsync<OutboxDispatchItem>(
                new CommandDefinition(sql, new { BatchSize = batchSize }, transaction: trans, cancellationToken: ct));
            await trans.CommitAsync(ct);
            return items.AsList();
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    public async Task MarkOutboxDeliveredAsync(long outboxId, CancellationToken ct = default)
    {
        const string sql = @"
            UPDATE NotificationOutbox
            SET status = 'Delivered',
                processed_at_utc = SYSUTCDATETIME(),
                last_error = NULL
            WHERE outbox_id = @OutboxId
              AND status = 'Processing';";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql, new { OutboxId = outboxId }, cancellationToken: ct));
    }

    public async Task MarkOutboxRetryOrFailedAsync(
        long outboxId,
        int currentRetryCount,
        int maxRetries,
        string error,
        CancellationToken ct = default)
    {
        int nextRetry = currentRetryCount + 1;
        bool exhausted = nextRetry >= maxRetries;
        int delaySeconds = (int)Math.Min(300, Math.Pow(2, nextRetry) * 5);
        string safeError = string.IsNullOrWhiteSpace(error) ? "Delivery error" : error.Trim();
        if (safeError.Length > 500) safeError = safeError[..500];

        const string sql = @"
            UPDATE NotificationOutbox
            SET status = @Status,
                retry_count = @NextRetry,
                next_attempt_utc = DATEADD(SECOND, @DelaySeconds, SYSUTCDATETIME()),
                last_error = @Error,
                processed_at_utc = CASE WHEN @Status = 'Failed' THEN SYSUTCDATETIME() ELSE NULL END
            WHERE outbox_id = @OutboxId
              AND status = 'Processing';";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql, new
        {
            OutboxId = outboxId,
            Status = exhausted ? "Failed" : "Pending",
            NextRetry = nextRetry,
            DelaySeconds = delaySeconds,
            Error = safeError
        }, cancellationToken: ct));
    }

    private static bool IsAllowedByPreferences(PrefRow pref, string eventType)
    {
        if (!pref.InAppEnabled) return false;

        return eventType switch
        {
            NotificationEventTypes.RequestCreated
                or NotificationEventTypes.NewRequestOpportunity
                or NotificationEventTypes.RequestUpdated
                or NotificationEventTypes.RequestCancelled => pref.RequestUpdatesEnabled,

            NotificationEventTypes.OfferSubmitted
                or NotificationEventTypes.OfferReceived
                or NotificationEventTypes.CounterOfferReceived
                or NotificationEventTypes.OfferAccepted
                or NotificationEventTypes.OfferRejected
                or NotificationEventTypes.OfferWithdrawn
                or NotificationEventTypes.NegotiationClosed
                or NotificationEventTypes.FinalOfferReceived
                or NotificationEventTypes.FinalOfferSubmitted => pref.OfferUpdatesEnabled,

            NotificationEventTypes.JobCreated
                or NotificationEventTypes.JobStarted
                or NotificationEventTypes.JobCompleted
                or NotificationEventTypes.JobCancelled
                or NotificationEventTypes.InspectionProposed
                or NotificationEventTypes.InspectionAccepted
                or NotificationEventTypes.InspectionRejected
                or NotificationEventTypes.InspectionCancelled
                or NotificationEventTypes.InspectionStarted
                or NotificationEventTypes.InspectionCompleted => pref.JobUpdatesEnabled,

            NotificationEventTypes.NewMessage => pref.MessageAlertsEnabled,

            NotificationEventTypes.ReviewReceived => pref.ReviewAlertsEnabled,

            _ => true
        };
    }

    private sealed class PrefRow
    {
        public bool InAppEnabled { get; set; }
        public bool RequestUpdatesEnabled { get; set; }
        public bool OfferUpdatesEnabled { get; set; }
        public bool JobUpdatesEnabled { get; set; }
        public bool MessageAlertsEnabled { get; set; }
        public bool ReviewAlertsEnabled { get; set; }
    }
}
