using Dapper;

namespace Availync.Data.Catalogue;

public sealed class PublicProviderProfileRepository(
    ISqlConnectionFactory connectionFactory)
    : IPublicProviderProfileRepository
{
    public async Task<PublicProviderProfile?> GetPublicProfileAsync(
        int providerUserId,
        CancellationToken cancellationToken = default)
    {
        const string profileSql = """
            SELECT
                pp.user_id AS ProviderId,
                u.DisplayName AS DisplayName,
                pp.bio AS Bio,
                pp.claimed_experience_years AS ClaimedExperienceYears,
                pp.area_id AS AreaId,
                a.name AS AreaName,
                pp.address_text AS AddressText,
                pp.latitude AS Latitude,
                pp.longitude AS Longitude,
                pp.service_radius_km AS ServiceRadiusKm,
                stats.rating_avg AS RatingAverage,
                stats.review_count AS ReviewCount,
                stats.completed_jobs AS CompletedJobs
            FROM dbo.ProviderProfiles pp
            INNER JOIN dbo.AspNetUsers u
                ON u.Id = pp.user_id
            LEFT JOIN dbo.Areas a
                ON a.area_id = pp.area_id
            LEFT JOIN dbo.vw_ProviderStats stats
                ON stats.provider_user_id = pp.user_id
            WHERE pp.user_id = @ProviderUserId
              AND pp.profile_status = 'Active'
              AND u.IsActive = 1
              AND u.EmailConfirmed = 1;
            """;

        const string listingsSql = """
            SELECT
                ps.provider_service_id AS Id,
                ps.category_id AS CategoryId,
                c.name AS CategoryName,
                ps.title AS Title,
                ps.description AS Description,
                ps.price_model AS PriceModel,
                ps.price_amount AS PriceAmount,
                s.skill_id AS SkillId,
                s.name AS SkillName
            FROM dbo.ProviderServices ps
            INNER JOIN dbo.ServiceCategories c
                ON c.category_id = ps.category_id
            LEFT JOIN dbo.ProviderServiceSkills pss
                ON pss.provider_service_id = ps.provider_service_id
            LEFT JOIN dbo.Skills s
                ON s.skill_id = pss.skill_id
               AND s.is_active = 1
            WHERE ps.provider_user_id = @ProviderUserId
              AND ps.is_active = 1
              AND c.is_active = 1
            ORDER BY ps.provider_service_id, s.name;
            """;

        const string portfolioSql = """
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

        var profile = await connection.QuerySingleOrDefaultAsync<ProfileRow>(
            new CommandDefinition(
                profileSql,
                new { ProviderUserId = providerUserId },
                cancellationToken: cancellationToken));

        if (profile is null)
            return null;

        var listingRows = await connection.QueryAsync<ListingRow>(
            new CommandDefinition(
                listingsSql,
                new { ProviderUserId = providerUserId },
                cancellationToken: cancellationToken));

        var listings = listingRows
            .GroupBy(row => new
            {
                row.Id,
                row.CategoryId,
                row.CategoryName,
                row.Title,
                row.Description,
                row.PriceModel,
                row.PriceAmount
            })
            .Select(group => new PublicProviderListing(
                group.Key.Id,
                group.Key.CategoryId,
                group.Key.CategoryName,
                group.Key.Title,
                group.Key.Description,
                group.Key.PriceModel,
                group.Key.PriceAmount,
                group
                    .Where(row => row.SkillId.HasValue)
                    .Select(row => new CatalogueName(
                        row.SkillId!.Value,
                        row.SkillName!))
                    .ToList()))
            .ToList();

        var portfolio = await connection.QueryAsync<ProviderPortfolioItem>(
            new CommandDefinition(
                portfolioSql,
                new { ProviderUserId = providerUserId },
                cancellationToken: cancellationToken));

        return new PublicProviderProfile(
            profile.ProviderId,
            profile.DisplayName,
            profile.Bio,
            profile.ClaimedExperienceYears,
            profile.AreaId,
            profile.AreaName,
            profile.AddressText,
            profile.Latitude,
            profile.Longitude,
            profile.ServiceRadiusKm,
            profile.RatingAverage,
            profile.ReviewCount,
            profile.CompletedJobs,
            listings,
            portfolio.AsList());
    }

    private sealed class ProfileRow
    {
        public int ProviderId { get; set; }
        public string DisplayName { get; set; } = "";
        public string? Bio { get; set; }
        public int? ClaimedExperienceYears { get; set; }
        public int? AreaId { get; set; }
        public string? AreaName { get; set; }
        public string? AddressText { get; set; }
        public decimal Latitude { get; set; }
        public decimal Longitude { get; set; }
        public decimal ServiceRadiusKm { get; set; }
        public decimal? RatingAverage { get; set; }
        public int ReviewCount { get; set; }
        public int CompletedJobs { get; set; }
    }

    private sealed class ListingRow
    {
        public int Id { get; set; }
        public int CategoryId { get; set; }
        public string CategoryName { get; set; } = "";
        public string Title { get; set; } = "";
        public string? Description { get; set; }
        public string PriceModel { get; set; } = "";
        public decimal? PriceAmount { get; set; }
        public int? SkillId { get; set; }
        public string? SkillName { get; set; }
    }
}
