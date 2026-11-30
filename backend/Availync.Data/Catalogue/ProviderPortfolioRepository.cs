using Dapper;

namespace Availync.Data.Catalogue;

public sealed class ProviderPortfolioRepository(
    ISqlConnectionFactory connectionFactory)
    : IProviderPortfolioRepository
{
    public async Task<IReadOnlyList<ProviderPortfolioItem>> GetItemsAsync(
        int providerUserId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                portfolio_item_id AS Id,
                title AS Title,
                description AS Description,
                media_url AS MediaUrl,
                created_at AS CreatedAtUtc,
                CAST('Provider-submitted, not verified' AS NVARCHAR(100))
                    AS VerificationLabel
            FROM dbo.PortfolioItems
            WHERE provider_user_id = @ProviderUserId
            ORDER BY created_at DESC, portfolio_item_id DESC;
            """;

        await using var connection = connectionFactory.Create();

        var items = await connection.QueryAsync<ProviderPortfolioItem>(
            new CommandDefinition(
                sql,
                new { ProviderUserId = providerUserId },
                cancellationToken: cancellationToken));

        return items.AsList();
    }

    public async Task<int> CreateItemAsync(
        int providerUserId,
        ProviderPortfolioWriteModel model,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO dbo.PortfolioItems
            (
                provider_user_id,
                title,
                description,
                media_url,
                created_at
            )
            OUTPUT INSERTED.portfolio_item_id
            VALUES
            (
                @ProviderUserId,
                @Title,
                @Description,
                @MediaUrl,
                SYSUTCDATETIME()
            );
            """;

        await using var connection = connectionFactory.Create();

        return await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(
                sql,
                new
                {
                    ProviderUserId = providerUserId,
                    model.Title,
                    model.Description,
                    model.MediaUrl
                },
                cancellationToken: cancellationToken));
    }

    public async Task<bool> UpdateItemAsync(
        int providerUserId,
        int itemId,
        ProviderPortfolioWriteModel model,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE dbo.PortfolioItems
            SET
                title = @Title,
                description = @Description,
                media_url = @MediaUrl
            WHERE portfolio_item_id = @ItemId
              AND provider_user_id = @ProviderUserId;
            """;

        await using var connection = connectionFactory.Create();

        var affected = await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    ItemId = itemId,
                    ProviderUserId = providerUserId,
                    model.Title,
                    model.Description,
                    model.MediaUrl
                },
                cancellationToken: cancellationToken));

        return affected > 0;
    }

    public async Task<bool> DeleteItemAsync(
        int providerUserId,
        int itemId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            DELETE FROM dbo.PortfolioItems
            WHERE portfolio_item_id = @ItemId
              AND provider_user_id = @ProviderUserId;
            """;

        await using var connection = connectionFactory.Create();

        var affected = await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    ItemId = itemId,
                    ProviderUserId = providerUserId
                },
                cancellationToken: cancellationToken));

        return affected > 0;
    }
}
