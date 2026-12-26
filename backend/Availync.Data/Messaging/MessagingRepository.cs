using Dapper;
using Availync.Data.Marketplace;
using Availync.Data.Notifications;
using Microsoft.Data.SqlClient;

namespace Availync.Data.Messaging;

public sealed class MessagingRepository : IMessagingRepository
{
    public const int MaxMessageLength = 2000;

    private readonly ISqlConnectionFactory _connectionFactory;
    private readonly INotificationRepository _notifications;

    public MessagingRepository(
        ISqlConnectionFactory connectionFactory,
        INotificationRepository notifications)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
    }

    public async Task<int> EnsureConversationInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        int requestId,
        int customerUserId,
        int providerUserId,
        CancellationToken ct = default)
    {
        const string findSql = @"
            SELECT conversation_id
            FROM Conversations WITH (UPDLOCK, HOLDLOCK)
            WHERE request_id = @RequestId
              AND customer_user_id = @CustomerUserId
              AND provider_user_id = @ProviderUserId;";

        var existingId = await connection.ExecuteScalarAsync<int?>(
            new CommandDefinition(findSql, new
            {
                RequestId = requestId,
                CustomerUserId = customerUserId,
                ProviderUserId = providerUserId
            }, transaction, cancellationToken: ct));

        if (existingId.HasValue)
        {
            return existingId.Value;
        }

        const string insertSql = @"
            INSERT INTO Conversations (request_id, customer_user_id, provider_user_id, status, created_at_utc, updated_at_utc)
            VALUES (@RequestId, @CustomerUserId, @ProviderUserId, 'Active', SYSUTCDATETIME(), SYSUTCDATETIME());
            SELECT CAST(SCOPE_IDENTITY() AS int);";

        return await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(insertSql, new
            {
                RequestId = requestId,
                CustomerUserId = customerUserId,
                ProviderUserId = providerUserId
            }, transaction, cancellationToken: ct));
    }

    public async Task LinkConversationToJobInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        int requestId,
        int jobId,
        int customerUserId,
        int providerUserId,
        CancellationToken ct = default)
    {
        int conversationId = await EnsureConversationInTransactionAsync(
            connection, transaction, requestId, customerUserId, providerUserId, ct);

        const string linkSql = @"
            UPDATE Conversations
            SET job_id = @JobId,
                updated_at_utc = SYSUTCDATETIME()
            WHERE conversation_id = @ConversationId
              AND job_id IS NULL;";

        await connection.ExecuteAsync(
            new CommandDefinition(linkSql, new { ConversationId = conversationId, JobId = jobId }, transaction, cancellationToken: ct));
    }

    public async Task<ClearedConversationInfo?> ClearConversationForCompletedJobInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        int jobId,
        int requestId,
        CancellationToken ct = default)
    {
        const string lockSql = @"
            SELECT conversation_id AS ConversationId,
                   customer_user_id AS CustomerUserId,
                   provider_user_id AS ProviderUserId,
                   status AS Status,
                   cleared_at_utc AS ClearedAtUtc
            FROM Conversations WITH (UPDLOCK, HOLDLOCK)
            WHERE job_id = @JobId OR request_id = @RequestId;";

        var conv = await connection.QuerySingleOrDefaultAsync<ConvClearRow>(
            new CommandDefinition(lockSql, new { JobId = jobId, RequestId = requestId }, transaction, cancellationToken: ct));

        if (conv == null)
        {
            return null;
        }

        const string clearSql = @"
            DELETE FROM Messages WHERE conversation_id = @ConversationId;

            UPDATE Conversations
            SET status = 'Cleared',
                job_id = COALESCE(job_id, @JobId),
                cleared_at_utc = COALESCE(cleared_at_utc, SYSUTCDATETIME()),
                cleared_reason = COALESCE(cleared_reason, 'JobCompleted'),
                customer_last_read_msg_id = NULL,
                provider_last_read_msg_id = NULL,
                updated_at_utc = SYSUTCDATETIME()
            WHERE conversation_id = @ConversationId;

            UPDATE o
            SET status = 'Suppressed',
                processed_at_utc = SYSUTCDATETIME()
            FROM NotificationOutbox o
            INNER JOIN Notifications n ON n.notification_id = o.notification_id
            WHERE n.related_entity_type = 'Conversation'
              AND n.related_entity_id = @ConversationId
              AND n.event_type = @MessageEventType
              AND o.status IN ('Pending', 'Processing');

            UPDATE Notifications
            SET is_read = 1,
                read_at_utc = COALESCE(read_at_utc, SYSUTCDATETIME()),
                expires_at_utc = COALESCE(expires_at_utc, SYSUTCDATETIME())
            WHERE related_entity_type = 'Conversation'
              AND related_entity_id = @ConversationId
              AND event_type = @MessageEventType;";

        await connection.ExecuteAsync(
            new CommandDefinition(clearSql, new
            {
                conv.ConversationId,
                JobId = jobId,
                MessageEventType = NotificationEventTypes.NewMessage
            }, transaction, cancellationToken: ct));

        DateTime clearedAt = await connection.ExecuteScalarAsync<DateTime>(
            new CommandDefinition(
                "SELECT cleared_at_utc FROM Conversations WHERE conversation_id = @ConversationId;",
                new { conv.ConversationId },
                transaction,
                cancellationToken: ct));

        return new ClearedConversationInfo(
            conv.ConversationId,
            jobId,
            requestId,
            conv.CustomerUserId,
            conv.ProviderUserId,
            DateTime.SpecifyKind(clearedAt, DateTimeKind.Utc));
    }

    public async Task<PagedResult<ConversationDto>> GetConversationsAsync(
        int userId,
        int page = 1,
        int pageSize = 20,
        string? role = null,
        CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, 100_000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        int offset = (page - 1) * pageSize;

        string roleFilter = role?.Trim().ToLowerInvariant() switch
        {
            "customer" => "c.customer_user_id = @UserId",
            "provider" => "c.provider_user_id = @UserId",
            null or "" => "(c.customer_user_id = @UserId OR c.provider_user_id = @UserId)",
            _ => throw new ArgumentException("Role filter must be 'customer' or 'provider'.", nameof(role))
        };

        string sql = $@"
            SELECT COUNT(*)
            FROM Conversations c
            WHERE {roleFilter}
              AND c.status = 'Active';

            SELECT
                c.conversation_id AS ConversationId,
                c.request_id AS RequestId,
                c.job_id AS JobId,
                c.customer_user_id AS CustomerUserId,
                cu.DisplayName AS CustomerName,
                c.provider_user_id AS ProviderUserId,
                pu.DisplayName AS ProviderName,
                ps.title AS ServiceTitle,
                sc.name AS CategoryName,
                r.status AS RequestStatus,
                j.status AS JobStatus,
                c.status AS Status,
                c.created_at_utc AS CreatedAtUtc,
                c.updated_at_utc AS UpdatedAtUtc,
                c.cleared_at_utc AS ClearedAtUtc,
                c.cleared_reason AS ClearedReason,
                lm.message_content AS LastMessagePreview,
                lm.created_at_utc AS LastMessageAtUtc,
                (
                    SELECT COUNT(*)
                    FROM Messages m
                    WHERE m.conversation_id = c.conversation_id
                      AND m.sender_user_id <> @UserId
                      AND m.read_at_utc IS NULL
                ) AS UnreadCount
            FROM Conversations c
            INNER JOIN ServiceRequests r ON r.request_id = c.request_id
            INNER JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
            INNER JOIN ServiceCategories sc ON sc.category_id = ps.category_id
            INNER JOIN AspNetUsers cu ON cu.Id = c.customer_user_id
            INNER JOIN AspNetUsers pu ON pu.Id = c.provider_user_id
            LEFT JOIN Jobs j ON j.job_id = c.job_id
            OUTER APPLY (
                SELECT TOP 1 m.message_content, m.created_at_utc
                FROM Messages m
                WHERE m.conversation_id = c.conversation_id
                ORDER BY m.created_at_utc DESC, m.message_id DESC
            ) lm
            WHERE {roleFilter}
              AND c.status = 'Active'
            ORDER BY COALESCE(lm.created_at_utc, c.updated_at_utc) DESC, c.conversation_id DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        using var multi = await conn.QueryMultipleAsync(
            new CommandDefinition(sql, new { UserId = userId, Offset = offset, PageSize = pageSize }, cancellationToken: ct));

        int totalCount = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<ConversationDto>()).AsList();
        return new PagedResult<ConversationDto>(items, totalCount, page, pageSize);
    }

    public async Task<ConversationDto?> GetConversationByIdAsync(
        int conversationId,
        int userId,
        CancellationToken ct = default)
    {
        const string sql = @"
            SELECT
                c.conversation_id AS ConversationId,
                c.request_id AS RequestId,
                c.job_id AS JobId,
                c.customer_user_id AS CustomerUserId,
                cu.DisplayName AS CustomerName,
                c.provider_user_id AS ProviderUserId,
                pu.DisplayName AS ProviderName,
                ps.title AS ServiceTitle,
                sc.name AS CategoryName,
                r.status AS RequestStatus,
                j.status AS JobStatus,
                c.status AS Status,
                c.created_at_utc AS CreatedAtUtc,
                c.updated_at_utc AS UpdatedAtUtc,
                c.cleared_at_utc AS ClearedAtUtc,
                c.cleared_reason AS ClearedReason,
                CASE WHEN c.status = 'Active' THEN lm.message_content ELSE NULL END AS LastMessagePreview,
                CASE WHEN c.status = 'Active' THEN lm.created_at_utc ELSE NULL END AS LastMessageAtUtc,
                CASE WHEN c.status = 'Active' THEN (
                    SELECT COUNT(*)
                    FROM Messages m
                    WHERE m.conversation_id = c.conversation_id
                      AND m.sender_user_id <> @UserId
                      AND m.read_at_utc IS NULL
                ) ELSE 0 END AS UnreadCount
            FROM Conversations c
            INNER JOIN ServiceRequests r ON r.request_id = c.request_id
            INNER JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
            INNER JOIN ServiceCategories sc ON sc.category_id = ps.category_id
            INNER JOIN AspNetUsers cu ON cu.Id = c.customer_user_id
            INNER JOIN AspNetUsers pu ON pu.Id = c.provider_user_id
            LEFT JOIN Jobs j ON j.job_id = c.job_id
            OUTER APPLY (
                SELECT TOP 1 m.message_content, m.created_at_utc
                FROM Messages m
                WHERE m.conversation_id = c.conversation_id
                ORDER BY m.created_at_utc DESC, m.message_id DESC
            ) lm
            WHERE c.conversation_id = @ConversationId;";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        var dto = await conn.QuerySingleOrDefaultAsync<ConversationDto>(
            new CommandDefinition(sql, new { ConversationId = conversationId, UserId = userId }, cancellationToken: ct));

        if (dto == null)
        {
            return null;
        }

        if (dto.CustomerUserId != userId && dto.ProviderUserId != userId)
        {
            throw new UnauthorizedAccessException("You are not a participant in this conversation.");
        }

        return dto;
    }

    public async Task<PagedResult<MessageDto>> GetMessagesAsync(
        int conversationId,
        int userId,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, 100_000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        int offset = (page - 1) * pageSize;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        const string checkSql = @"
            SELECT customer_user_id AS CustomerUserId,
                   provider_user_id AS ProviderUserId,
                   status AS Status
            FROM Conversations
            WHERE conversation_id = @ConversationId;";

        var conv = await conn.QuerySingleOrDefaultAsync<ConvAccessRow>(
            new CommandDefinition(checkSql, new { ConversationId = conversationId }, cancellationToken: ct));

        if (conv == null)
        {
            throw new ConversationNotFoundException($"Conversation #{conversationId} was not found.");
        }

        if (conv.CustomerUserId != userId && conv.ProviderUserId != userId)
        {
            throw new UnauthorizedAccessException("You are not authorized to access this conversation.");
        }

        if (string.Equals(conv.Status, "Cleared", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConversationClearedException("This conversation was cleared after job completion.");
        }

        const string sql = @"
            UPDATE Messages
            SET delivered_at_utc = COALESCE(delivered_at_utc, SYSUTCDATETIME())
            WHERE conversation_id = @ConversationId
              AND sender_user_id <> @UserId
              AND delivered_at_utc IS NULL;

            SELECT COUNT(*)
            FROM Messages
            WHERE conversation_id = @ConversationId;

            SELECT
                m.message_id AS MessageId,
                m.conversation_id AS ConversationId,
                m.sender_user_id AS SenderUserId,
                u.DisplayName AS SenderName,
                m.message_content AS MessageContent,
                m.created_at_utc AS CreatedAtUtc,
                m.delivered_at_utc AS DeliveredAtUtc,
                m.read_at_utc AS ReadAtUtc
            FROM Messages m
            INNER JOIN AspNetUsers u ON u.Id = m.sender_user_id
            WHERE m.conversation_id = @ConversationId
            ORDER BY m.created_at_utc DESC, m.message_id DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;";

        using var multi = await conn.QueryMultipleAsync(
            new CommandDefinition(sql, new
            {
                ConversationId = conversationId,
                UserId = userId,
                Offset = offset,
                PageSize = pageSize
            }, cancellationToken: ct));

        int totalCount = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<MessageDto>()).AsList();
        items.Reverse();
        return new PagedResult<MessageDto>(items, totalCount, page, pageSize);
    }

    public async Task<SendMessageResult> SendMessageAsync(
        int conversationId,
        int senderUserId,
        string content,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new ArgumentException("Message content cannot be empty.", nameof(content));
        }

        string trimmed = content.Trim();
        if (trimmed.Length > MaxMessageLength)
        {
            throw new ArgumentException($"Message cannot exceed {MaxMessageLength} characters.", nameof(content));
        }

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(ct);

        try
        {
            const string lockSql = @"
                SELECT c.conversation_id AS ConversationId,
                       c.request_id AS RequestId,
                       c.job_id AS JobId,
                       c.customer_user_id AS CustomerUserId,
                       c.provider_user_id AS ProviderUserId,
                       c.status AS Status,
                       j.status AS JobStatus
                FROM Conversations c WITH (UPDLOCK, HOLDLOCK)
                LEFT JOIN Jobs j WITH (UPDLOCK, HOLDLOCK) ON j.job_id = c.job_id
                WHERE c.conversation_id = @ConversationId;";

            var conv = await conn.QuerySingleOrDefaultAsync<ConvSendRow>(
                new CommandDefinition(lockSql, new { ConversationId = conversationId }, trans, cancellationToken: ct));

            if (conv == null)
            {
                throw new ConversationNotFoundException($"Conversation #{conversationId} was not found.");
            }

            if (conv.CustomerUserId != senderUserId && conv.ProviderUserId != senderUserId)
            {
                throw new UnauthorizedAccessException("You are not a participant in this conversation.");
            }

            if (string.Equals(conv.Status, "Cleared", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(conv.JobStatus, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                throw new ConversationClearedException("Messaging is closed because the job has been completed.");
            }

            const string insertMsgSql = @"
                INSERT INTO Messages (conversation_id, sender_user_id, message_content, created_at_utc)
                VALUES (@ConversationId, @SenderUserId, @Content, SYSUTCDATETIME());
                DECLARE @MessageId BIGINT = SCOPE_IDENTITY();

                UPDATE Conversations
                SET updated_at_utc = SYSUTCDATETIME()
                WHERE conversation_id = @ConversationId;

                SELECT
                    m.message_id AS MessageId,
                    m.conversation_id AS ConversationId,
                    m.sender_user_id AS SenderUserId,
                    u.DisplayName AS SenderName,
                    m.message_content AS MessageContent,
                    m.created_at_utc AS CreatedAtUtc,
                    m.delivered_at_utc AS DeliveredAtUtc,
                    m.read_at_utc AS ReadAtUtc
                FROM Messages m
                INNER JOIN AspNetUsers u ON u.Id = m.sender_user_id
                WHERE m.message_id = @MessageId;";

            var message = await conn.QuerySingleAsync<MessageDto>(
                new CommandDefinition(insertMsgSql, new
                {
                    ConversationId = conversationId,
                    SenderUserId = senderUserId,
                    Content = trimmed
                }, trans, cancellationToken: ct));

            int recipientUserId = conv.CustomerUserId == senderUserId
                ? conv.ProviderUserId
                : conv.CustomerUserId;

            // Privacy: never copy private message text into notification titles or descriptions.
            int? notificationId = await _notifications.CreateInTransactionAsync(
                conn,
                trans,
                new CreateNotificationCommand(
                    RecipientUserId: recipientUserId,
                    EventType: NotificationEventTypes.NewMessage,
                    Title: $"New message from {message.SenderName}",
                    Description: conv.JobId.HasValue
                        ? $"You received a new message for Job #{conv.JobId.Value}."
                        : $"You received a new message for Request #{conv.RequestId}.",
                    RelatedEntityType: "Conversation",
                    RelatedEntityId: conversationId,
                    DedupeKey: null),
                ct);

            await trans.CommitAsync(ct);

            return new SendMessageResult(message, recipientUserId, notificationId);
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<MarkReadResult> MarkConversationReadAsync(
        int conversationId,
        int userId,
        CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(ct);

        try
        {
            const string lockSql = @"
                SELECT customer_user_id AS CustomerUserId,
                       provider_user_id AS ProviderUserId,
                       status AS Status
                FROM Conversations WITH (UPDLOCK, HOLDLOCK)
                WHERE conversation_id = @ConversationId;";

            var conv = await conn.QuerySingleOrDefaultAsync<ConvAccessRow>(
                new CommandDefinition(lockSql, new { ConversationId = conversationId }, trans, cancellationToken: ct));

            if (conv == null)
            {
                throw new ConversationNotFoundException($"Conversation #{conversationId} was not found.");
            }

            if (conv.CustomerUserId != userId && conv.ProviderUserId != userId)
            {
                throw new UnauthorizedAccessException("You are not authorized to access this conversation.");
            }

            if (string.Equals(conv.Status, "Cleared", StringComparison.OrdinalIgnoreCase))
            {
                throw new ConversationClearedException("This conversation has already been cleared.");
            }

            const string markSql = @"
                UPDATE Messages
                SET read_at_utc = SYSUTCDATETIME(),
                    delivered_at_utc = COALESCE(delivered_at_utc, SYSUTCDATETIME())
                WHERE conversation_id = @ConversationId
                  AND sender_user_id <> @UserId
                  AND read_at_utc IS NULL;

                DECLARE @Updated INT = @@ROWCOUNT;
                DECLARE @MaxMsgId BIGINT = (
                    SELECT MAX(message_id)
                    FROM Messages
                    WHERE conversation_id = @ConversationId
                      AND sender_user_id <> @UserId
                      AND read_at_utc IS NOT NULL
                );

                IF @UserId = @CustomerUserId
                BEGIN
                    UPDATE Conversations
                    SET customer_last_read_msg_id = COALESCE(@MaxMsgId, customer_last_read_msg_id),
                        customer_last_read_at_utc = SYSUTCDATETIME()
                    WHERE conversation_id = @ConversationId;
                END
                ELSE
                BEGIN
                    UPDATE Conversations
                    SET provider_last_read_msg_id = COALESCE(@MaxMsgId, provider_last_read_msg_id),
                        provider_last_read_at_utc = SYSUTCDATETIME()
                    WHERE conversation_id = @ConversationId;
                END

                UPDATE Notifications
                SET is_read = 1,
                    read_at_utc = COALESCE(read_at_utc, SYSUTCDATETIME())
                WHERE recipient_user_id = @UserId
                  AND related_entity_type = 'Conversation'
                  AND related_entity_id = @ConversationId
                  AND event_type = @MessageEventType
                  AND is_read = 0;

                SELECT @Updated AS UpdatedCount, @MaxMsgId AS LastReadMessageId, SYSUTCDATETIME() AS ReadAtUtc;";

            var row = await conn.QuerySingleAsync<MarkReadRow>(
                new CommandDefinition(markSql, new
                {
                    ConversationId = conversationId,
                    UserId = userId,
                    conv.CustomerUserId,
                    MessageEventType = NotificationEventTypes.NewMessage
                }, trans, cancellationToken: ct));

            await trans.CommitAsync(ct);

            int otherUserId = conv.CustomerUserId == userId ? conv.ProviderUserId : conv.CustomerUserId;

            return new MarkReadResult(
                conversationId,
                row.UpdatedCount,
                row.LastReadMessageId,
                DateTime.SpecifyKind(row.ReadAtUtc, DateTimeKind.Utc),
                otherUserId);
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<int> GetTotalUnreadMessageCountAsync(int userId, string? role = null, CancellationToken ct = default)
    {
        string roleFilter = role?.Trim().ToLowerInvariant() switch
        {
            "customer" => "c.customer_user_id = @UserId",
            "provider" => "c.provider_user_id = @UserId",
            null or "" => "(c.customer_user_id = @UserId OR c.provider_user_id = @UserId)",
            _ => throw new ArgumentException("Role filter must be 'customer' or 'provider'.", nameof(role))
        };

        string sql = $@"
            SELECT COUNT(*)
            FROM Messages m
            INNER JOIN Conversations c ON c.conversation_id = m.conversation_id
            WHERE c.status = 'Active'
              AND {roleFilter}
              AND m.sender_user_id <> @UserId
              AND m.read_at_utc IS NULL;";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        return await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: ct));
    }

    public async Task<bool> IsParticipantAsync(int conversationId, int userId, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT COUNT(*)
            FROM Conversations
            WHERE conversation_id = @ConversationId
              AND (customer_user_id = @UserId OR provider_user_id = @UserId);";

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        return await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, new { ConversationId = conversationId, UserId = userId }, cancellationToken: ct)) == 1;
    }

    public async Task<ConversationReportResult> ReportConversationAsync(
        int conversationId,
        int reportingUserId,
        string reason,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Report reason is required.", nameof(reason));

        string safeReason = reason.Trim();
        if (safeReason.Length > 500) safeReason = safeReason[..500];

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(ct);

        try
        {
            const string checkSql = @"
                SELECT customer_user_id AS CustomerUserId,
                       provider_user_id AS ProviderUserId,
                       status AS Status
                FROM Conversations
                WHERE conversation_id = @ConversationId;";

            var conv = await conn.QuerySingleOrDefaultAsync<ConvAccessRow>(
                new CommandDefinition(checkSql, new { ConversationId = conversationId }, trans, cancellationToken: ct));

            if (conv == null)
            {
                throw new ConversationNotFoundException($"Conversation #{conversationId} was not found.");
            }

            if (conv.CustomerUserId != reportingUserId && conv.ProviderUserId != reportingUserId)
            {
                throw new UnauthorizedAccessException("You are not a participant in this conversation.");
            }

            const string insertSql = @"
                INSERT INTO ConversationReports (conversation_id, reported_by_user_id, reason, status, created_at_utc)
                VALUES (@ConversationId, @ReportingUserId, @Reason, 'Open', SYSUTCDATETIME());
                SELECT CAST(SCOPE_IDENTITY() AS int);";

            int reportId = await conn.ExecuteScalarAsync<int>(
                new CommandDefinition(insertSql, new
                {
                    ConversationId = conversationId,
                    ReportingUserId = reportingUserId,
                    Reason = safeReason
                }, trans, cancellationToken: ct));

            var adminIds = await _notifications.GetAdminUserIdsAsync(conn, trans, ct);
            foreach (int adminId in adminIds)
            {
                await _notifications.CreateInTransactionAsync(
                    conn,
                    trans,
                    new CreateNotificationCommand(
                        RecipientUserId: adminId,
                        EventType: NotificationEventTypes.ConversationReported,
                        Title: $"Conversation #{conversationId} reported",
                        Description: $"Report #{reportId} was submitted for moderation review.",
                        RelatedEntityType: "Conversation",
                        RelatedEntityId: conversationId,
                        DedupeKey: $"conv-report:{reportId}:admin:{adminId}",
                        IsEssential: true),
                    ct);
            }

            await _notifications.CreateInTransactionAsync(
                conn,
                trans,
                new CreateNotificationCommand(
                    RecipientUserId: reportingUserId,
                    EventType: NotificationEventTypes.ConversationReportConfirmed,
                    Title: "Report received",
                    Description: $"Your report (#{reportId}) has been logged for moderation review.",
                    RelatedEntityType: "Conversation",
                    RelatedEntityId: conversationId,
                    DedupeKey: $"conv-report:{reportId}:user:{reportingUserId}",
                    IsEssential: true),
                ct);

            await trans.CommitAsync(ct);
            return new ConversationReportResult(reportId, conversationId, adminIds);
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    private sealed class ConvClearRow
    {
        public int ConversationId { get; set; }
        public int CustomerUserId { get; set; }
        public int ProviderUserId { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime? ClearedAtUtc { get; set; }
    }

    private sealed class ConvAccessRow
    {
        public int CustomerUserId { get; set; }
        public int ProviderUserId { get; set; }
        public string Status { get; set; } = string.Empty;
    }

    private sealed class ConvSendRow
    {
        public int ConversationId { get; set; }
        public int RequestId { get; set; }
        public int? JobId { get; set; }
        public int CustomerUserId { get; set; }
        public int ProviderUserId { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? JobStatus { get; set; }
    }

    private sealed class MarkReadRow
    {
        public int UpdatedCount { get; set; }
        public long? LastReadMessageId { get; set; }
        public DateTime ReadAtUtc { get; set; }
    }
}
