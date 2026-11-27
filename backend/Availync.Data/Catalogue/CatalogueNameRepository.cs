
using Dapper;

namespace Availync.Data.Catalogue;

public sealed class CatalogueNameRepository(
    ISqlConnectionFactory connectionFactory)
    : ICatalogueNameRepository
{
    public async Task<IReadOnlyList<CatalogueName>>
        GetActiveCategoriesAsync(
            CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                category_id AS Id,
                name AS Name
            FROM dbo.ServiceCategories
            WHERE is_active = 1
            ORDER BY name, category_id;
            """;

        await using var connection = connectionFactory.Create();

        var results = await connection.QueryAsync<CatalogueName>(
            new CommandDefinition(
                sql,
                cancellationToken: cancellationToken));

        return results.AsList();
    }

    public async Task<IReadOnlyList<CatalogueName>>
        GetActiveSkillsForCategoryAsync(
            int categoryId,
            CancellationToken cancellationToken = default)
    {
        if (categoryId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(categoryId),
                "Category ID must be greater than zero.");
        }

        const string sql = """
            SELECT
                s.skill_id AS Id,
                s.name AS Name
            FROM dbo.CategorySkills cs
            INNER JOIN dbo.Skills s
                ON s.skill_id = cs.skill_id
            INNER JOIN dbo.ServiceCategories c
                ON c.category_id = cs.category_id
            WHERE cs.category_id = @CategoryId
              AND s.is_active = 1
              AND c.is_active = 1
            ORDER BY s.name, s.skill_id;
            """;

        await using var connection = connectionFactory.Create();

        var results = await connection.QueryAsync<CatalogueName>(
            new CommandDefinition(
                sql,
                new { CategoryId = categoryId },
                cancellationToken: cancellationToken));

        return results.AsList();
    }

    public async Task<IReadOnlyList<CatalogueName>>
        GetActiveAreasAsync(
            CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                area_id AS Id,
                name AS Name
            FROM dbo.Areas
            WHERE is_active = 1
            ORDER BY name, area_id;
            """;

        await using var connection = connectionFactory.Create();

        var results = await connection.QueryAsync<CatalogueName>(
            new CommandDefinition(
                sql,
                cancellationToken: cancellationToken));

        return results.AsList();
    }
}
