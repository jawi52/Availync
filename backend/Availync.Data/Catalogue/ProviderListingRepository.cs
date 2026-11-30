using Dapper;

namespace Availync.Data.Catalogue;

public sealed class ProviderListingRepository(
    ISqlConnectionFactory connectionFactory)
    : IProviderListingRepository
{
    public async Task<IReadOnlyList<ProviderListing>> GetListingsAsync(
        int providerUserId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                ps.provider_service_id AS Id,
                ps.category_id AS CategoryId,
                ps.title AS Title,
                ps.description AS Description,
                ps.price_model AS PriceModel,
                ps.price_amount AS PriceAmount,
                ps.is_active AS IsActive,
                s.skill_id AS SkillId,
                s.name AS SkillName
            FROM dbo.ProviderServices ps
            LEFT JOIN dbo.ProviderServiceSkills pss
                ON pss.provider_service_id = ps.provider_service_id
            LEFT JOIN dbo.Skills s
                ON s.skill_id = pss.skill_id
            WHERE ps.provider_user_id = @ProviderUserId
            ORDER BY ps.provider_service_id, s.name;
            """;

        await using var connection = connectionFactory.Create();

        var rows = await connection.QueryAsync<ListingRow>(
            new CommandDefinition(
                sql,
                new { ProviderUserId = providerUserId },
                cancellationToken: cancellationToken));

        return rows
            .GroupBy(row => new
            {
                row.Id,
                row.CategoryId,
                row.Title,
                row.Description,
                row.PriceModel,
                row.PriceAmount,
                row.IsActive
            })
            .Select(group => new ProviderListing(
                group.Key.Id,
                group.Key.CategoryId,
                group.Key.Title,
                group.Key.Description,
                group.Key.PriceModel,
                group.Key.PriceAmount,
                group.Key.IsActive,
                group
                    .Where(row => row.SkillId.HasValue)
                    .Select(row => new CatalogueName(
                        row.SkillId!.Value,
                        row.SkillName!))
                    .ToList()))
            .ToList();
    }

    public async Task<int> CreateListingAsync(
        int providerUserId,
        ProviderListingWriteModel model,
        CancellationToken cancellationToken = default)
    {
        ValidateModel(model);

        await using var connection = connectionFactory.Create();
        await connection.OpenAsync(cancellationToken);

        await using var transaction =
            await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            await EnsureProviderProfileExistsAsync(
                connection,
                transaction,
                providerUserId,
                cancellationToken);

            await ValidateCategoryAndSkillsAsync(
                connection,
                transaction,
                model,
                cancellationToken);

            const string insertSql = """
                INSERT INTO dbo.ProviderServices
                (
                    provider_user_id,
                    category_id,
                    title,
                    description,
                    price_model,
                    price_amount,
                    is_active,
                    created_at,
                    updated_at
                )
                OUTPUT INSERTED.provider_service_id
                VALUES
                (
                    @ProviderUserId,
                    @CategoryId,
                    @Title,
                    @Description,
                    @PriceModel,
                    @PriceAmount,
                    @IsActive,
                    SYSUTCDATETIME(),
                    SYSUTCDATETIME()
                );
                """;

            var listingId = await connection.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    insertSql,
                    new
                    {
                        ProviderUserId = providerUserId,
                        model.CategoryId,
                        model.Title,
                        model.Description,
                        model.PriceModel,
                        model.PriceAmount,
                        model.IsActive
                    },
                    transaction,
                    cancellationToken: cancellationToken));

            await ReplaceSkillsAsync(
                connection,
                transaction,
                listingId,
                model.SkillIds,
                cancellationToken);

            await SynchronizeProfileStatusAsync(
                connection,
                transaction,
                providerUserId,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            return listingId;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<bool> UpdateListingAsync(
        int providerUserId,
        int listingId,
        ProviderListingWriteModel model,
        CancellationToken cancellationToken = default)
    {
        ValidateModel(model);

        await using var connection = connectionFactory.Create();
        await connection.OpenAsync(cancellationToken);

        await using var transaction =
            await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            await EnsureProviderProfileExistsAsync(
                connection,
                transaction,
                providerUserId,
                cancellationToken);

            await ValidateCategoryAndSkillsAsync(
                connection,
                transaction,
                model,
                cancellationToken);

            const string updateSql = """
                UPDATE dbo.ProviderServices
                SET
                    category_id = @CategoryId,
                    title = @Title,
                    description = @Description,
                    price_model = @PriceModel,
                    price_amount = @PriceAmount,
                    is_active = @IsActive,
                    updated_at = SYSUTCDATETIME()
                WHERE provider_service_id = @ListingId
                  AND provider_user_id = @ProviderUserId;
                """;

            var affected = await connection.ExecuteAsync(
                new CommandDefinition(
                    updateSql,
                    new
                    {
                        ListingId = listingId,
                        ProviderUserId = providerUserId,
                        model.CategoryId,
                        model.Title,
                        model.Description,
                        model.PriceModel,
                        model.PriceAmount,
                        model.IsActive
                    },
                    transaction,
                    cancellationToken: cancellationToken));

            if (affected == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            await ReplaceSkillsAsync(
                connection,
                transaction,
                listingId,
                model.SkillIds,
                cancellationToken);

            await SynchronizeProfileStatusAsync(
                connection,
                transaction,
                providerUserId,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            return true;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<bool> DeleteListingAsync(
        int providerUserId,
        int listingId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = connectionFactory.Create();
        await connection.OpenAsync(cancellationToken);

        await using var transaction =
            await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            await EnsureProviderProfileExistsAsync(
                connection,
                transaction,
                providerUserId,
                cancellationToken);

            const string sql = """
                UPDATE dbo.ProviderServices
                SET
                    is_active = 0,
                    updated_at = SYSUTCDATETIME()
                WHERE provider_service_id = @ListingId
                  AND provider_user_id = @ProviderUserId;
                """;

            var affected = await connection.ExecuteAsync(
                new CommandDefinition(
                    sql,
                    new
                    {
                        ListingId = listingId,
                        ProviderUserId = providerUserId
                    },
                    transaction,
                    cancellationToken: cancellationToken));

            if (affected == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            await SynchronizeProfileStatusAsync(
                connection,
                transaction,
                providerUserId,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            return true;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static void ValidateModel(ProviderListingWriteModel model)
    {
        if (model.CategoryId <= 0)
            throw new ArgumentException("Category ID must be greater than zero.");

        if (string.IsNullOrWhiteSpace(model.Title))
            throw new ArgumentException("Listing title is required.");

        if (model.Title.Length > 150)
            throw new ArgumentException("Listing title cannot exceed 150 characters.");

        if (model.Description?.Length > 2000)
            throw new ArgumentException("Description cannot exceed 2000 characters.");

        if (!new[] { "Fixed", "Starting", "Hourly", "Quote" }
            .Contains(model.PriceModel, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "Price model must be Fixed, Starting, Hourly, or Quote.");
        }

        if (model.PriceAmount < 0)
            throw new ArgumentException("Price cannot be negative.");

        if (!string.Equals(
                model.PriceModel,
                "Quote",
                StringComparison.OrdinalIgnoreCase)
            && !model.PriceAmount.HasValue)
        {
            throw new ArgumentException(
                "A price is required for Fixed, Starting, and Hourly listings.");
        }

        if (model.SkillIds.Any(id => id <= 0))
            throw new ArgumentException("Skill IDs must be greater than zero.");

        if (model.SkillIds.Distinct().Count() != model.SkillIds.Count)
            throw new ArgumentException("Duplicate skill IDs are not allowed.");
    }

    private static async Task EnsureProviderProfileExistsAsync(
        System.Data.IDbConnection connection,
        System.Data.IDbTransaction transaction,
        int providerUserId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT COUNT(1)
            FROM dbo.ProviderProfiles WITH (UPDLOCK, HOLDLOCK)
            WHERE user_id = @ProviderUserId;
            """;

        var exists = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(
                sql,
                new { ProviderUserId = providerUserId },
                transaction,
                cancellationToken: cancellationToken));

        if (exists == 0)
        {
            throw new ArgumentException(
                "Create your provider profile before creating a listing.");
        }
    }

    private static async Task ValidateCategoryAndSkillsAsync(
        System.Data.IDbConnection connection,
        System.Data.IDbTransaction transaction,
        ProviderListingWriteModel model,
        CancellationToken cancellationToken)
    {
        const string categorySql = """
            SELECT COUNT(1)
            FROM dbo.ServiceCategories
            WHERE category_id = @CategoryId
              AND is_active = 1;
            """;

        var categoryExists = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(
                categorySql,
                new { model.CategoryId },
                transaction,
                cancellationToken: cancellationToken));

        if (categoryExists == 0)
        {
            throw new ArgumentException(
                "The selected category does not exist or is inactive.");
        }

        if (model.SkillIds.Count == 0)
            return;

        const string skillsSql = """
            SELECT COUNT(DISTINCT s.skill_id)
            FROM dbo.CategorySkills cs
            INNER JOIN dbo.Skills s
                ON s.skill_id = cs.skill_id
            WHERE cs.category_id = @CategoryId
              AND s.is_active = 1
              AND s.skill_id IN @SkillIds;
            """;

        var validSkillCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(
                skillsSql,
                new
                {
                    model.CategoryId,
                    SkillIds = model.SkillIds
                },
                transaction,
                cancellationToken: cancellationToken));

        if (validSkillCount != model.SkillIds.Count)
        {
            throw new ArgumentException(
                "One or more selected skills are invalid or do not belong to this category.");
        }
    }

    private static async Task ReplaceSkillsAsync(
        System.Data.IDbConnection connection,
        System.Data.IDbTransaction transaction,
        int listingId,
        IReadOnlyList<int> skillIds,
        CancellationToken cancellationToken)
    {
        const string deleteSql = """
            DELETE FROM dbo.ProviderServiceSkills
            WHERE provider_service_id = @ListingId;
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                deleteSql,
                new { ListingId = listingId },
                transaction,
                cancellationToken: cancellationToken));

        if (skillIds.Count == 0)
            return;

        const string insertSql = """
            INSERT INTO dbo.ProviderServiceSkills
            (
                provider_service_id,
                skill_id
            )
            VALUES
            (
                @ListingId,
                @SkillId
            );
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                insertSql,
                skillIds.Select(skillId => new
                {
                    ListingId = listingId,
                    SkillId = skillId
                }),
                transaction,
                cancellationToken: cancellationToken));
    }

    private static async Task SynchronizeProfileStatusAsync(
        System.Data.IDbConnection connection,
        System.Data.IDbTransaction transaction,
        int providerUserId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE dbo.ProviderProfiles
            SET
                profile_status =
                    CASE
                        WHEN profile_status = 'Suspended'
                            THEN 'Suspended'
                        WHEN EXISTS
                        (
                            SELECT 1
                            FROM dbo.ProviderServices
                            WHERE provider_user_id = @ProviderUserId
                              AND is_active = 1
                        )
                        AND EXISTS
                        (
                            SELECT 1
                            FROM dbo.ProviderAvailabilityRules
                            WHERE provider_user_id = @ProviderUserId
                        )
                            THEN 'Active'
                        ELSE 'Draft'
                    END,
                updated_at = SYSUTCDATETIME()
            WHERE user_id = @ProviderUserId;
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new { ProviderUserId = providerUserId },
                transaction,
                cancellationToken: cancellationToken));
    }

    private sealed class ListingRow
    {
        public int Id { get; set; }
        public int CategoryId { get; set; }
        public string Title { get; set; } = "";
        public string? Description { get; set; }
        public string PriceModel { get; set; } = "";
        public decimal? PriceAmount { get; set; }
        public bool IsActive { get; set; }
        public int? SkillId { get; set; }
        public string? SkillName { get; set; }
    }
}
