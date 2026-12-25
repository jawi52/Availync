using Availync.Data;
using Dapper;

namespace Availync.Api.Auth;

public interface IAdminAuditService
{
    Task LogAsync(
        int adminUserId,
        string actionType,
        string entityType,
        int? entityId,
        string summary,
        CancellationToken ct = default);

    Task RecordTermsAcceptanceAsync(
        int userId,
        string termsVersion,
        string source,
        CancellationToken ct = default);

    Task<string?> GetLatestTermsVersionAsync(
        int userId,
        CancellationToken ct = default);
}

public sealed class AdminAuditService(
    ISqlConnectionFactory connectionFactory,
    ILogger<AdminAuditService> logger) : IAdminAuditService
{
    public async Task LogAsync(
        int adminUserId,
        string actionType,
        string entityType,
        int? entityId,
        string summary,
        CancellationToken ct = default)
    {
        var safeAction = Truncate(actionType, 60);
        var safeEntity = Truncate(entityType, 40);
        var safeSummary = Truncate(summary, 500);

        logger.LogInformation(
            "AdminAudit: ActorUserId={ActorUserId} Action={ActionType} Entity={EntityType} EntityId={EntityId} Summary={Summary}",
            adminUserId,
            safeAction,
            safeEntity,
            entityId,
            safeSummary);

        try
        {
            const string sql = """
                IF OBJECT_ID(N'dbo.AdminAuditLogs', N'U') IS NOT NULL
                BEGIN
                    INSERT INTO dbo.AdminAuditLogs (admin_user_id, action_type, entity_type, entity_id, summary)
                    VALUES (@AdminUserId, @ActionType, @EntityType, @EntityId, @Summary);
                END;
                """;

            await using var conn = connectionFactory.Create();
            await conn.OpenAsync(ct);
            await conn.ExecuteAsync(new CommandDefinition(
                sql,
                new
                {
                    AdminUserId = adminUserId,
                    ActionType = safeAction,
                    EntityType = safeEntity,
                    EntityId = entityId,
                    Summary = safeSummary
                },
                cancellationToken: ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not persist AdminAuditLogs row for Action={ActionType}.", safeAction);
        }
    }

    public async Task RecordTermsAcceptanceAsync(
        int userId,
        string termsVersion,
        string source,
        CancellationToken ct = default)
    {
        try
        {
            const string sql = """
                IF OBJECT_ID(N'dbo.UserConsentLogs', N'U') IS NOT NULL
                BEGIN
                    INSERT INTO dbo.UserConsentLogs (user_id, terms_version, consent_source)
                    VALUES (@UserId, @TermsVersion, @ConsentSource);
                END;
                """;

            await using var conn = connectionFactory.Create();
            await conn.OpenAsync(ct);
            await conn.ExecuteAsync(new CommandDefinition(
                sql,
                new
                {
                    UserId = userId,
                    TermsVersion = Truncate(termsVersion, 32),
                    ConsentSource = Truncate(source, 40)
                },
                cancellationToken: ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not persist UserConsentLogs row for UserId={UserId}.", userId);
        }
    }

    public async Task<string?> GetLatestTermsVersionAsync(
        int userId,
        CancellationToken ct = default)
    {
        try
        {
            const string sql = """
                IF OBJECT_ID(N'dbo.UserConsentLogs', N'U') IS NOT NULL
                BEGIN
                    SELECT TOP 1 terms_version
                    FROM dbo.UserConsentLogs
                    WHERE user_id = @UserId
                    ORDER BY accepted_at_utc DESC, consent_id DESC;
                END;
                ELSE
                    SELECT CAST(NULL AS VARCHAR(32));
                """;

            await using var conn = connectionFactory.Create();
            await conn.OpenAsync(ct);
            return await conn.ExecuteScalarAsync<string?>(new CommandDefinition(
                sql,
                new { UserId = userId },
                cancellationToken: ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not read UserConsentLogs for UserId={UserId}.", userId);
            return null;
        }
    }

    private static string Truncate(string value, int maxLen)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLen ? value : value[..maxLen];
    }
}
