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
                FROM dbo.ProviderProfiles
                WHERE user_id = @UserId
                  AND profile_status = 'Active'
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
}