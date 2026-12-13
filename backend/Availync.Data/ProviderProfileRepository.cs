using Dapper;

namespace Availync.Data;

public sealed class ProviderProfileRepository(
    SqlConnectionFactory connectionFactory)
    : IProviderProfileRepository
{
    public async Task<bool> IsActiveProviderAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT CASE WHEN EXISTS
            (
                SELECT 1
                FROM dbo.ProviderProfiles pp
                INNER JOIN dbo.AspNetUsers u ON u.Id = pp.user_id
                WHERE pp.user_id = @UserId
                  AND pp.profile_status = 'Active'
                  AND u.IsActive = 1
                  AND u.EmailConfirmed = 1
            )
            THEN CAST(1 AS bit)
            ELSE CAST(0 AS bit)
            END;
            """;

        using var connection = connectionFactory.Create();

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                sql,
                new { UserId = userId },
                cancellationToken: cancellationToken));
    }

    public async Task<bool> HasProviderProfileAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT CASE WHEN EXISTS
            (
                SELECT 1
                FROM dbo.ProviderProfiles
                WHERE user_id = @UserId
            )
            THEN CAST(1 AS bit)
            ELSE CAST(0 AS bit)
            END;

        """;

        using var connection = connectionFactory.Create();

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                sql,
                new { UserId = userId },
                cancellationToken: cancellationToken));
    }

    public async Task<bool> HasNonSuspendedProviderProfileAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT CASE WHEN EXISTS
            (
                SELECT 1
                FROM dbo.ProviderProfiles pp
                INNER JOIN dbo.AspNetUsers u ON u.Id = pp.user_id
                WHERE pp.user_id = @UserId
                  AND pp.profile_status <> 'Suspended'
                  AND u.IsActive = 1
                  AND u.EmailConfirmed = 1
            )
            THEN CAST(1 AS bit)
            ELSE CAST(0 AS bit)
            END;
            """;

        using var connection = connectionFactory.Create();

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                sql,
                new { UserId = userId },
                cancellationToken: cancellationToken));
    }
}
