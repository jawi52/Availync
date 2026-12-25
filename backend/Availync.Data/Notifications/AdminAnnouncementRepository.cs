using Dapper;
using Availync.Data.Marketplace;
using Microsoft.Data.SqlClient;

namespace Availync.Data.Notifications;

public sealed record AdminAnnouncementDto(
    int AnnouncementId,
    int CreatedByUserId,
    string Title,
    string Message,
    string Category,
    string Priority,
    string TargetAudience,
    string? TargetProvince,
    string? TargetCity,
    int? TargetLocationId,
    string Status,
    DateTime? ScheduledPublishUtc,
    DateTime? PublishedAtUtc,
    DateTime? ExpiresAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    int DeliveredCount);

public sealed record AdminAuditLogDto(
    long AuditId,
    int AdminUserId,
    string AdminName,
    string ActionType,
    string EntityType,
    int? EntityId,
    string Summary,
    DateTime CreatedAtUtc);

public sealed record SaveAnnouncementCommand(
    string Title,
    string Message,
    string Category,
    string Priority,
    string TargetAudience,
    string? TargetProvince,
    string? TargetCity,
    int? TargetLocationId,
    DateTime? ScheduledPublishUtc,
    DateTime? ExpiresAtUtc);

public interface IAdminAnnouncementRepository
{
    Task<PagedResult<AdminAnnouncementDto>> GetAllAsync(int page = 1, int pageSize = 20, CancellationToken ct = default);
    Task<int> CreateDraftAsync(int adminUserId, SaveAnnouncementCommand cmd, CancellationToken ct = default);
    Task<bool> UpdateDraftAsync(int announcementId, int adminUserId, SaveAnnouncementCommand cmd, CancellationToken ct = default);
    Task<int> PublishAsync(int announcementId, int adminUserId, CancellationToken ct = default);
    Task<bool> SetStatusAsync(int announcementId, int adminUserId, string status, CancellationToken ct = default);
    Task<PagedResult<AdminAuditLogDto>> GetAuditLogsAsync(int page = 1, int pageSize = 30, CancellationToken ct = default);
}

public sealed class AdminAnnouncementRepository : IAdminAnnouncementRepository
{
    private readonly ISqlConnectionFactory _connectionFactory;
    private readonly INotificationRepository _notifications;

    public AdminAnnouncementRepository(
        ISqlConnectionFactory connectionFactory,
        INotificationRepository notifications)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
    }

    public async Task<PagedResult<AdminAnnouncementDto>> GetAllAsync(int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, 100_000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        int offset = (page - 1) * pageSize;

        const string sql = """
            IF OBJECT_ID(N'dbo.AdminAnnouncements', N'U') IS NULL
            BEGIN
                SELECT 0;
                RETURN;
            END;

            SELECT COUNT(*) FROM AdminAnnouncements;

            SELECT
                a.announcement_id AS AnnouncementId,
                a.created_by_user_id AS CreatedByUserId,
                a.title AS Title,
                a.message AS Message,
                a.category AS Category,
                a.priority AS Priority,
                a.target_audience AS TargetAudience,
                a.target_province AS TargetProvince,
                a.target_city AS TargetCity,
                a.target_location_id AS TargetLocationId,
                a.status AS Status,
                a.scheduled_publish_utc AS ScheduledPublishUtc,
                a.published_at_utc AS PublishedAtUtc,
                a.expires_at_utc AS ExpiresAtUtc,
                a.created_at_utc AS CreatedAtUtc,
                a.updated_at_utc AS UpdatedAtUtc,
                (SELECT COUNT(*) FROM AdminAnnouncementDeliveries d WHERE d.announcement_id = a.announcement_id) AS DeliveredCount
            FROM AdminAnnouncements a
            ORDER BY a.created_at_utc DESC, a.announcement_id DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        using var multi = await conn.QueryMultipleAsync(new CommandDefinition(sql, new { Offset = offset, PageSize = pageSize }, cancellationToken: ct));
        int total = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<AdminAnnouncementDto>()).AsList();
        return new PagedResult<AdminAnnouncementDto>(items, total, page, pageSize);
    }

    public async Task<int> CreateDraftAsync(int adminUserId, SaveAnnouncementCommand cmd, CancellationToken ct = default)
    {
        ValidateCommand(cmd);
        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            const string sql = """
                INSERT INTO AdminAnnouncements (
                    created_by_user_id, title, message, category, priority, target_audience,
                    target_province, target_city, target_location_id, status, scheduled_publish_utc, expires_at_utc
                )
                VALUES (
                    @AdminUserId, @Title, @Message, @Category, @Priority, @TargetAudience,
                    @TargetProvince, @TargetCity, @TargetLocationId, 'Draft', @ScheduledPublishUtc, @ExpiresAtUtc
                );
                SELECT CAST(SCOPE_IDENTITY() AS int);
                """;
            int id = await conn.ExecuteScalarAsync<int>(new CommandDefinition(sql, new
            {
                AdminUserId = adminUserId,
                Title = cmd.Title.Trim(),
                Message = cmd.Message.Trim(),
                cmd.Category,
                cmd.Priority,
                cmd.TargetAudience,
                TargetProvince = string.IsNullOrWhiteSpace(cmd.TargetProvince) ? null : cmd.TargetProvince.Trim(),
                TargetCity = string.IsNullOrWhiteSpace(cmd.TargetCity) ? null : cmd.TargetCity.Trim(),
                cmd.TargetLocationId,
                cmd.ScheduledPublishUtc,
                cmd.ExpiresAtUtc
            }, trans, cancellationToken: ct));

            await WriteAuditAsync(conn, trans, adminUserId, "AnnouncementCreated", "Announcement", id, $"Created draft announcement '{cmd.Title.Trim()}'.", ct);
            await trans.CommitAsync(ct);
            return id;
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<bool> UpdateDraftAsync(int announcementId, int adminUserId, SaveAnnouncementCommand cmd, CancellationToken ct = default)
    {
        ValidateCommand(cmd);
        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            int rows = await conn.ExecuteAsync(new CommandDefinition("""
                UPDATE AdminAnnouncements
                SET title = @Title,
                    message = @Message,
                    category = @Category,
                    priority = @Priority,
                    target_audience = @TargetAudience,
                    target_province = @TargetProvince,
                    target_city = @TargetCity,
                    target_location_id = @TargetLocationId,
                    scheduled_publish_utc = @ScheduledPublishUtc,
                    expires_at_utc = @ExpiresAtUtc,
                    updated_at_utc = SYSUTCDATETIME()
                WHERE announcement_id = @Id AND status = 'Draft';
                """, new
            {
                Id = announcementId,
                Title = cmd.Title.Trim(),
                Message = cmd.Message.Trim(),
                cmd.Category,
                cmd.Priority,
                cmd.TargetAudience,
                TargetProvince = string.IsNullOrWhiteSpace(cmd.TargetProvince) ? null : cmd.TargetProvince.Trim(),
                TargetCity = string.IsNullOrWhiteSpace(cmd.TargetCity) ? null : cmd.TargetCity.Trim(),
                cmd.TargetLocationId,
                cmd.ScheduledPublishUtc,
                cmd.ExpiresAtUtc
            }, trans, cancellationToken: ct));

            if (rows == 0)
            {
                await trans.RollbackAsync(ct);
                return false;
            }

            await WriteAuditAsync(conn, trans, adminUserId, "AnnouncementUpdated", "Announcement", announcementId, $"Updated draft announcement #{announcementId}.", ct);
            await trans.CommitAsync(ct);
            return true;
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<int> PublishAsync(int announcementId, int adminUserId, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            var ann = await conn.QuerySingleOrDefaultAsync<AnnRow>(new CommandDefinition("""
                SELECT announcement_id AS AnnouncementId, title AS Title, message AS Message,
                       category AS Category, priority AS Priority, target_audience AS TargetAudience,
                       target_city AS TargetCity, status AS Status
                FROM AdminAnnouncements WITH (UPDLOCK, HOLDLOCK)
                WHERE announcement_id = @Id;
                """, new { Id = announcementId }, trans, cancellationToken: ct));

            if (ann == null) throw new KeyNotFoundException($"Announcement #{announcementId} not found.");
            if (ann.Status is "Deactivated" or "Cancelled")
                throw new InvalidOperationException($"Cannot publish an announcement in '{ann.Status}' status.");

            await conn.ExecuteAsync(new CommandDefinition("""
                UPDATE AdminAnnouncements
                SET status = 'Published',
                    published_at_utc = COALESCE(published_at_utc, SYSUTCDATETIME()),
                    updated_at_utc = SYSUTCDATETIME()
                WHERE announcement_id = @Id;
                """, new { Id = announcementId }, trans, cancellationToken: ct));

            const string recipientSql = """
                SELECT DISTINCT u.Id
                FROM AspNetUsers u
                WHERE u.IsActive = 1
                  AND u.EmailConfirmed = 1
                  AND (
                      @Audience = 'All'
                      OR (@Audience = 'Providers' AND EXISTS (SELECT 1 FROM ProviderProfiles pp WHERE pp.user_id = u.Id))
                      OR (@Audience = 'Customers' AND NOT EXISTS (SELECT 1 FROM ProviderProfiles pp WHERE pp.user_id = u.Id))
                  )
                  AND (
                      @TargetCity IS NULL
                      OR EXISTS (
                          SELECT 1 FROM ProviderProfiles pp
                          WHERE pp.user_id = u.Id AND pp.address_text LIKE '%' + @TargetCity + '%'
                      )
                      OR EXISTS (
                          SELECT 1 FROM ServiceRequests sr
                          WHERE sr.customer_user_id = u.Id AND sr.location_label LIKE '%' + @TargetCity + '%'
                      )
                  )
                  AND NOT EXISTS (
                      SELECT 1 FROM AdminAnnouncementDeliveries d
                      WHERE d.announcement_id = @AnnId AND d.recipient_user_id = u.Id
                  );
                """;

            var recipients = (await conn.QueryAsync<int>(new CommandDefinition(recipientSql, new
            {
                Audience = ann.TargetAudience,
                TargetCity = string.IsNullOrWhiteSpace(ann.TargetCity) ? null : ann.TargetCity.Trim(),
                AnnId = announcementId
            }, trans, cancellationToken: ct))).AsList();

            int delivered = 0;
            foreach (int userId in recipients)
            {
                int? notifId = await _notifications.CreateInTransactionAsync(conn, trans, new CreateNotificationCommand(
                    RecipientUserId: userId,
                    EventType: $"Announcement:{ann.Category}",
                    Title: $"[{ann.Priority}] {ann.Title}",
                    Description: ann.Message.Length > 600 ? ann.Message[..600] : ann.Message,
                    RelatedEntityType: null,
                    RelatedEntityId: null,
                    DedupeKey: $"announcement:{announcementId}:user:{userId}",
                    IsEssential: ann.Priority is "High" or "Urgent"), ct);

                await conn.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO AdminAnnouncementDeliveries (announcement_id, recipient_user_id, notification_id)
                    VALUES (@AnnId, @UserId, @NotifId);
                    """, new { AnnId = announcementId, UserId = userId, NotifId = notifId }, trans, cancellationToken: ct));
                delivered++;
            }

            await WriteAuditAsync(conn, trans, adminUserId, "AnnouncementPublished", "Announcement", announcementId,
                $"Published announcement #{announcementId} to {delivered} recipient(s) ({ann.TargetAudience}).", ct);

            await trans.CommitAsync(ct);
            return delivered;
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<bool> SetStatusAsync(int announcementId, int adminUserId, string status, CancellationToken ct = default)
    {
        if (status is not ("Deactivated" or "Cancelled"))
            throw new ArgumentException("Status must be Deactivated or Cancelled.", nameof(status));

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            int rows = await conn.ExecuteAsync(new CommandDefinition("""
                UPDATE AdminAnnouncements
                SET status = @Status, updated_at_utc = SYSUTCDATETIME()
                WHERE announcement_id = @Id;
                """, new { Id = announcementId, Status = status }, trans, cancellationToken: ct));

            if (rows == 0)
            {
                await trans.RollbackAsync(ct);
                return false;
            }

            await WriteAuditAsync(conn, trans, adminUserId, $"Announcement{status}", "Announcement", announcementId,
                $"Set announcement #{announcementId} status to {status}.", ct);
            await trans.CommitAsync(ct);
            return true;
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<PagedResult<AdminAuditLogDto>> GetAuditLogsAsync(int page = 1, int pageSize = 30, CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, 100_000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        int offset = (page - 1) * pageSize;

        const string sql = """
            IF OBJECT_ID(N'dbo.AdminAuditLogs', N'U') IS NULL
            BEGIN
                SELECT 0;
                RETURN;
            END;

            SELECT COUNT(*) FROM AdminAuditLogs;

            SELECT
                l.audit_id AS AuditId,
                l.admin_user_id AS AdminUserId,
                u.DisplayName AS AdminName,
                l.action_type AS ActionType,
                l.entity_type AS EntityType,
                l.entity_id AS EntityId,
                l.summary AS Summary,
                l.created_at_utc AS CreatedAtUtc
            FROM AdminAuditLogs l
            INNER JOIN AspNetUsers u ON u.Id = l.admin_user_id
            ORDER BY l.created_at_utc DESC, l.audit_id DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        using var multi = await conn.QueryMultipleAsync(new CommandDefinition(sql, new { Offset = offset, PageSize = pageSize }, cancellationToken: ct));
        int total = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<AdminAuditLogDto>()).AsList();
        return new PagedResult<AdminAuditLogDto>(items, total, page, pageSize);
    }

    private static Task WriteAuditAsync(
        SqlConnection conn,
        SqlTransaction trans,
        int adminUserId,
        string actionType,
        string entityType,
        int? entityId,
        string summary,
        CancellationToken ct)
    {
        return conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO AdminAuditLogs (admin_user_id, action_type, entity_type, entity_id, summary)
            VALUES (@AdminUserId, @ActionType, @EntityType, @EntityId, @Summary);
            """, new { AdminUserId = adminUserId, ActionType = actionType, EntityType = entityType, EntityId = entityId, Summary = summary }, trans, cancellationToken: ct));
    }

    private static void ValidateCommand(SaveAnnouncementCommand cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd.Title) || cmd.Title.Trim().Length > 200)
            throw new ArgumentException("Title is required (max 200 chars).");
        if (string.IsNullOrWhiteSpace(cmd.Message) || cmd.Message.Trim().Length > 1500)
            throw new ArgumentException("Message is required (max 1500 chars).");
    }

    private sealed class AnnRow
    {
        public int AnnouncementId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Priority { get; set; } = string.Empty;
        public string TargetAudience { get; set; } = string.Empty;
        public string? TargetCity { get; set; }
        public string Status { get; set; } = string.Empty;
    }
}
