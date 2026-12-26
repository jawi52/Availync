using Dapper;

namespace Availync.Data.Catalogue;

public sealed class ProviderCatalogueRepository(
    SqlConnectionFactory connectionFactory)
    : IProviderCatalogueRepository
{
    public async Task<ProviderProfileDetails?> GetProfileAsync(
        int providerUserId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                pp.user_id AS ProviderUserId,
                pp.profile_status AS ProfileStatus,
                pp.bio AS Bio,
                pp.claimed_experience_years AS ClaimedExperienceYears,
                pp.area_id AS AreaId,
                a.name AS AreaName,
                pp.address_text AS AddressText,
                pp.latitude AS Latitude,
                pp.longitude AS Longitude,
                pp.service_radius_km AS ServiceRadiusKm,
                pp.created_at AS CreatedAtUtc,
                pp.updated_at AS UpdatedAtUtc
            FROM dbo.ProviderProfiles pp
            LEFT JOIN dbo.Areas a
                ON a.area_id = pp.area_id
            WHERE pp.user_id = @ProviderUserId;
            """;

        await using var connection = connectionFactory.Create();

        return await connection.QuerySingleOrDefaultAsync<ProviderProfileDetails>(
            new CommandDefinition(
                sql,
                new { ProviderUserId = providerUserId },
                cancellationToken: cancellationToken));
    }

    public async Task<string> SaveProfileAsync(
        int providerUserId,
        ProviderProfileWriteModel model,
        CancellationToken cancellationToken = default)
    {
        await using var connection = connectionFactory.Create();
        await connection.OpenAsync(cancellationToken);

        await using var transaction =
            await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            decimal latitude;
            decimal longitude;

            if (model.AreaId.HasValue)
            {
                const string areaSql = """
                    SELECT latitude AS Latitude, longitude AS Longitude
                    FROM dbo.Areas WITH (UPDLOCK, HOLDLOCK)
                    WHERE area_id = @AreaId
                      AND is_active = 1;
                    """;

                var area =
                    await connection.QuerySingleOrDefaultAsync<AreaCoordinates>(
                        new CommandDefinition(
                            areaSql,
                            new { AreaId = model.AreaId.Value },
                            transaction,
                            cancellationToken: cancellationToken));

                if (area is null)
                {
                    throw new ArgumentException(
                        "The selected area does not exist or is inactive.");
                }

                latitude = area.Latitude;
                longitude = area.Longitude;
            }
            else
            {
                if (!model.Latitude.HasValue ||
                    !model.Longitude.HasValue)
                {
                    throw new ArgumentException(
                        "Provide an active area or both latitude and longitude.");
                }

                latitude = model.Latitude.Value;
                longitude = model.Longitude.Value;
            }

            const string existsSql = """
                SELECT profile_status
                FROM dbo.ProviderProfiles WITH (UPDLOCK, HOLDLOCK)
                WHERE user_id = @ProviderUserId;
                """;

            var existingStatus = await connection.ExecuteScalarAsync<string?>(
                new CommandDefinition(
                    existsSql,
                    new { ProviderUserId = providerUserId },
                    transaction,
                    cancellationToken: cancellationToken));

            if (string.Equals(existingStatus, "Suspended", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Suspended provider profiles cannot be modified.");
            }

            var exists = existingStatus is not null ? 1 : 0;

            string status;

            var parameters = new
            {
                ProviderUserId = providerUserId,
                model.Bio,
                model.ClaimedExperienceYears,
                model.AreaId,
                model.AddressText,
                Latitude = latitude,
                Longitude = longitude,
                model.ServiceRadiusKm
            };

            if (exists > 0)
            {
                const string updateSql = """
                    UPDATE dbo.ProviderProfiles
                    SET bio = @Bio,
                        claimed_experience_years = @ClaimedExperienceYears,
                        area_id = @AreaId,
                        address_text = @AddressText,
                        latitude = @Latitude,
                        longitude = @Longitude,
                        service_radius_km = @ServiceRadiusKm,
                        updated_at = SYSUTCDATETIME()
                    WHERE user_id = @ProviderUserId;

                    SELECT profile_status
                    FROM dbo.ProviderProfiles
                    WHERE user_id = @ProviderUserId;
                    """;

                status = await connection.ExecuteScalarAsync<string>(
                    new CommandDefinition(
                        updateSql,
                        parameters,
                        transaction,
                        cancellationToken: cancellationToken))
                    ?? throw new InvalidOperationException(
                        "The updated provider profile status could not be retrieved.");
            }
            else
            {
                const string insertSql = """
                    INSERT INTO dbo.ProviderProfiles
                    (
                        user_id,
                        bio,
                        claimed_experience_years,
                        area_id,
                        address_text,
                        latitude,
                        longitude,
                        service_radius_km,
                        profile_status,
                        created_at,
                        updated_at
                    )
                    VALUES
                    (
                        @ProviderUserId,
                        @Bio,
                        @ClaimedExperienceYears,
                        @AreaId,
                        @AddressText,
                        @Latitude,
                        @Longitude,
                        @ServiceRadiusKm,
                        'Draft',
                        SYSUTCDATETIME(),
                        SYSUTCDATETIME()
                    );

                    SELECT profile_status
                    FROM dbo.ProviderProfiles
                    WHERE user_id = @ProviderUserId;
                    """;

                status = await connection.ExecuteScalarAsync<string>(
                    new CommandDefinition(
                        insertSql,
                        parameters,
                        transaction,
                        cancellationToken: cancellationToken))
                    ?? throw new InvalidOperationException(
                        "The new provider profile status could not be retrieved.");
            }

            const string synchronizeStatusSql = """
                UPDATE dbo.ProviderProfiles
                SET profile_status = CASE
                    WHEN profile_status = 'Suspended' THEN 'Suspended'
                    WHEN EXISTS (SELECT 1 FROM dbo.ProviderServices WHERE provider_user_id = @ProviderUserId AND is_active = 1)
                     AND EXISTS (SELECT 1 FROM dbo.ProviderAvailabilityRules WHERE provider_user_id = @ProviderUserId)
                        THEN 'Active'
                    ELSE 'Draft'
                END,
                updated_at = SYSUTCDATETIME()
                WHERE user_id = @ProviderUserId;
                SELECT profile_status FROM dbo.ProviderProfiles WHERE user_id = @ProviderUserId;
                """;
            status = await connection.ExecuteScalarAsync<string>(
                new CommandDefinition(synchronizeStatusSql, new { ProviderUserId = providerUserId }, transaction,
                    cancellationToken: cancellationToken)) ?? status;

            await transaction.CommitAsync(cancellationToken);

            return status;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private sealed class AreaCoordinates
    {
        public decimal Latitude { get; set; }
        public decimal Longitude { get; set; }
    }
}

// Persists provider profiles while rejecting modifications to suspended profiles inside the transaction.
