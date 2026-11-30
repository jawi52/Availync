using System.Data;
using Availync.Core.Models;
using Dapper;

namespace Availync.Data.Loading;

/// <summary>
/// High-performance Dapper provider loader.
/// Retrieves complete provider aggregates in a single database round-trip via QueryMultipleAsync,
/// eliminating the N+1 query antipattern.
/// 
/// DSA / Architectural Notes:
/// - Operation: Batch aggregate hydration.
/// - Time Complexity: O(P + S + K + R + E + J) linear time across all fetched entities, where
///   P = providers, S = services, K = skills, R = weekly rules, E = exceptions, J = active jobs.
/// - Space Complexity: O(P + S + K + R + E + J) to store and index entities in memory.
/// - Memory grouping: Uses hash-based lookups (ILookup) for O(1) expected child assignment per provider.
/// </summary>
public class ProviderLoader : IProviderLoader
{
    private readonly ISqlConnectionFactory _connectionFactory;

    public ProviderLoader(ISqlConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
    }

    public async Task<IReadOnlyList<Provider>> LoadAllAsync(CancellationToken cancellationToken = default)
    {
        const string sql = @"
            -- 1. Profiles & Stats
            SELECT 
                pp.user_id                     AS Id,
                u.DisplayName                  AS Name,
                CAST(pp.latitude AS FLOAT)     AS Latitude,
                CAST(pp.longitude AS FLOAT)    AS Longitude,
                CAST(pp.service_radius_km AS FLOAT) AS ServiceRadiusKm,
                pp.claimed_experience_years    AS ClaimedExperienceYears,
                ISNULL(s.completed_jobs, 0)    AS CompletedJobs,
                CAST(ISNULL(s.rating_avg, 0.0) AS FLOAT) AS RatingAvg,
                ISNULL(s.review_count, 0)      AS ReviewCount,
                ISNULL(pi.portfolio_count, 0)  AS PortfolioCount
            FROM ProviderProfiles pp
            JOIN AspNetUsers u ON u.Id = pp.user_id
            LEFT JOIN vw_ProviderStats s ON s.provider_user_id = pp.user_id
            LEFT JOIN (
                SELECT provider_user_id, COUNT(*) AS portfolio_count
                FROM PortfolioItems
                GROUP BY provider_user_id
            ) pi ON pi.provider_user_id = pp.user_id
            WHERE pp.profile_status = 'Active'
              AND u.IsActive = 1
              AND u.EmailConfirmed = 1;

            -- 2. Services & Skills
            SELECT 
                ps.provider_service_id  AS ProviderServiceId,
                ps.provider_user_id     AS ProviderUserId,
                ps.category_id          AS CategoryId,
                ps.title                AS Title,
                ps.price_model          AS PriceModel,
                ps.price_amount         AS PriceAmount,
                pss.skill_id            AS SkillId
            FROM ProviderServices ps
            JOIN ProviderProfiles pp ON pp.user_id = ps.provider_user_id AND pp.profile_status = 'Active'
            JOIN AspNetUsers pu ON pu.Id = pp.user_id AND pu.IsActive = 1 AND pu.EmailConfirmed = 1
            JOIN ServiceCategories category ON category.category_id = ps.category_id AND category.is_active = 1
            LEFT JOIN ProviderServiceSkills pss ON pss.provider_service_id = ps.provider_service_id
            WHERE ps.is_active = 1;

            -- 3. Weekly Availability Rules
            SELECT 
                par.provider_user_id AS ProviderUserId,
                par.day_of_week      AS DayOfWeek,
                par.start_minute     AS StartMinute,
                par.end_minute       AS EndMinute
            FROM ProviderAvailabilityRules par
            JOIN ProviderProfiles pp ON pp.user_id = par.provider_user_id AND pp.profile_status = 'Active';

            -- 4. Availability Exceptions
            SELECT 
                pae.provider_user_id AS ProviderUserId,
                pae.starts_at_utc    AS StartsAtUtc,
                pae.ends_at_utc      AS EndsAtUtc,
                pae.is_available     AS IsAvailable
            FROM ProviderAvailabilityExceptions pae
            JOIN ProviderProfiles pp ON pp.user_id = pae.provider_user_id AND pp.profile_status = 'Active';

            -- 5. Busy Intervals (Accepted or InProgress Jobs)
            SELECT 
                ps.provider_user_id   AS ProviderUserId,
                ro.proposed_start_utc AS StartUtc,
                ro.proposed_end_utc   AS EndUtc
            FROM Jobs j
            JOIN ServiceRequests sr ON sr.request_id = j.request_id
            JOIN ProviderServices ps ON ps.provider_service_id = sr.provider_service_id
            JOIN RequestOffers ro ON ro.offer_id = j.accepted_offer_id
            JOIN ProviderProfiles pp ON pp.user_id = ps.provider_user_id AND pp.profile_status = 'Active'
            JOIN AspNetUsers pu ON pu.Id = pp.user_id AND pu.IsActive = 1 AND pu.EmailConfirmed = 1
            WHERE j.status IN ('Accepted', 'InProgress');
        ";

        await using var connection = _connectionFactory.Create();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var command = new CommandDefinition(sql, cancellationToken: cancellationToken);
        using var multi = await connection.QueryMultipleAsync(command);

        return AssembleProviders(multi);
    }

    public async Task<Provider?> LoadOneAsync(int providerId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
            -- 1. Profile & Stats
            SELECT 
                pp.user_id                     AS Id,
                u.DisplayName                  AS Name,
                CAST(pp.latitude AS FLOAT)     AS Latitude,
                CAST(pp.longitude AS FLOAT)    AS Longitude,
                CAST(pp.service_radius_km AS FLOAT) AS ServiceRadiusKm,
                pp.claimed_experience_years    AS ClaimedExperienceYears,
                ISNULL(s.completed_jobs, 0)    AS CompletedJobs,
                CAST(ISNULL(s.rating_avg, 0.0) AS FLOAT) AS RatingAvg,
                ISNULL(s.review_count, 0)      AS ReviewCount,
                ISNULL(pi.portfolio_count, 0)  AS PortfolioCount
            FROM ProviderProfiles pp
            JOIN AspNetUsers u ON u.Id = pp.user_id
            LEFT JOIN vw_ProviderStats s ON s.provider_user_id = pp.user_id
            LEFT JOIN (
                SELECT provider_user_id, COUNT(*) AS portfolio_count
                FROM PortfolioItems
                WHERE provider_user_id = @ProviderId
                GROUP BY provider_user_id
            ) pi ON pi.provider_user_id = pp.user_id
            WHERE pp.user_id = @ProviderId
              AND pp.profile_status = 'Active'
              AND u.IsActive = 1
              AND u.EmailConfirmed = 1;

            -- 2. Services & Skills
            SELECT 
                ps.provider_service_id  AS ProviderServiceId,
                ps.provider_user_id     AS ProviderUserId,
                ps.category_id          AS CategoryId,
                ps.title                AS Title,
                ps.price_model          AS PriceModel,
                ps.price_amount         AS PriceAmount,
                pss.skill_id            AS SkillId
            FROM ProviderServices ps
            JOIN ServiceCategories category ON category.category_id = ps.category_id AND category.is_active = 1
            LEFT JOIN ProviderServiceSkills pss ON pss.provider_service_id = ps.provider_service_id
            WHERE ps.provider_user_id = @ProviderId AND ps.is_active = 1;

            -- 3. Weekly Availability Rules
            SELECT 
                par.provider_user_id AS ProviderUserId,
                par.day_of_week      AS DayOfWeek,
                par.start_minute     AS StartMinute,
                par.end_minute       AS EndMinute
            FROM ProviderAvailabilityRules par
            WHERE par.provider_user_id = @ProviderId;

            -- 4. Availability Exceptions
            SELECT 
                pae.provider_user_id AS ProviderUserId,
                pae.starts_at_utc    AS StartsAtUtc,
                pae.ends_at_utc      AS EndsAtUtc,
                pae.is_available     AS IsAvailable
            FROM ProviderAvailabilityExceptions pae
            WHERE pae.provider_user_id = @ProviderId;

            -- 5. Busy Intervals (Accepted or InProgress Jobs)
            SELECT 
                ps.provider_user_id   AS ProviderUserId,
                ro.proposed_start_utc AS StartUtc,
                ro.proposed_end_utc   AS EndUtc
            FROM Jobs j
            JOIN ServiceRequests sr ON sr.request_id = j.request_id
            JOIN ProviderServices ps ON ps.provider_service_id = sr.provider_service_id
            JOIN RequestOffers ro ON ro.offer_id = j.accepted_offer_id
            WHERE ps.provider_user_id = @ProviderId AND j.status IN ('Accepted', 'InProgress');
        ";

        await using var connection = _connectionFactory.Create();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var command = new CommandDefinition(sql, new { ProviderId = providerId }, cancellationToken: cancellationToken);
        using var multi = await connection.QueryMultipleAsync(command);

        var list = AssembleProviders(multi);
        return list.Count > 0 ? list[0] : null;
    }

    private static List<Provider> AssembleProviders(SqlMapper.GridReader multi)
    {
        // 1. Read Provider Profiles
        var profiles = multi.Read<RawProviderRow>().ToList();
        if (profiles.Count == 0)
        {
            return new List<Provider>();
        }

        // 2. Read Services and aggregate their skills
        var rawServices = multi.Read<RawServiceRow>().ToList();

        // Group skills by ProviderServiceId
        var servicesByProvider = rawServices
            .GroupBy(s => s.ProviderUserId)
            .ToDictionary(
                g => g.Key,
                g => g.GroupBy(svc => svc.ProviderServiceId)
                      .Select(svcGroup =>
                      {
                          var first = svcGroup.First();
                          var pricingModel = Enum.TryParse<PricingModel>(first.PriceModel, ignoreCase: true, out var pm)
                              ? pm
                              : PricingModel.Quote;

                          var skillSet = new HashSet<int>();
                          foreach (var row in svcGroup)
                          {
                              if (row.SkillId.HasValue)
                              {
                                  skillSet.Add(row.SkillId.Value);
                              }
                          }

                          return new ProviderServiceListing(
                              first.ProviderServiceId,
                              first.CategoryId,
                              first.Title,
                              pricingModel,
                              first.PriceAmount,
                              skillSet
                          );
                      })
                      .ToDictionary(l => l.CategoryId, l => l)
            );

        // 3. Read Weekly Availability Rules
        var rawRules = multi.Read<RawRuleRow>().ToList();
        var rulesByProvider = rawRules
            .ToLookup(r => r.ProviderUserId, r => new WeeklyAvailabilityRule(r.DayOfWeek, r.StartMinute, r.EndMinute));

        // 4. Read Availability Exceptions
        var rawExceptions = multi.Read<RawExceptionRow>().ToList();
        var exceptionsByProvider = rawExceptions
            .ToLookup(e => e.ProviderUserId, e => new AvailabilityException(
                DateTime.SpecifyKind(e.StartsAtUtc, DateTimeKind.Utc),
                DateTime.SpecifyKind(e.EndsAtUtc, DateTimeKind.Utc),
                e.IsAvailable
            ));

        // 5. Read Booked Jobs (Busy Intervals)
        var rawJobs = multi.Read<RawJobIntervalRow>().ToList();
        var jobsByProvider = rawJobs
            .ToLookup(j => j.ProviderUserId, j => new TimeInterval(
                DateTime.SpecifyKind(j.StartUtc, DateTimeKind.Utc),
                DateTime.SpecifyKind(j.EndUtc, DateTimeKind.Utc)
            ));

        // Assemble aggregate root Provider objects
        var result = new List<Provider>(profiles.Count);
        foreach (var p in profiles)
        {
            var provider = new Provider
            {
                Id = p.Id,
                Name = string.IsNullOrWhiteSpace(p.Name) ? $"Provider #{p.Id}" : p.Name,
                Latitude = p.Latitude,
                Longitude = p.Longitude,
                ServiceRadiusKm = p.ServiceRadiusKm,
                ClaimedExperienceYears = p.ClaimedExperienceYears,
                CompletedJobs = p.CompletedJobs,
                RatingAvg = p.RatingAvg,
                ReviewCount = p.ReviewCount,
                PortfolioCount = p.PortfolioCount,
                Services = servicesByProvider.TryGetValue(p.Id, out var services) ? services : new Dictionary<int, ProviderServiceListing>(),
                WeeklyRules = rulesByProvider[p.Id].ToList(),
                Exceptions = exceptionsByProvider[p.Id].ToList(),
                BookedJobs = jobsByProvider[p.Id].ToList()
            };

            result.Add(provider);
        }

        return result;
    }

    #region Raw DTOs for Dapper mapping
    private sealed class RawProviderRow
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public double ServiceRadiusKm { get; set; }
        public int? ClaimedExperienceYears { get; set; }
        public int CompletedJobs { get; set; }
        public double RatingAvg { get; set; }
        public int ReviewCount { get; set; }
        public int PortfolioCount { get; set; }
    }

    private sealed class RawServiceRow
    {
        public int ProviderServiceId { get; set; }
        public int ProviderUserId { get; set; }
        public int CategoryId { get; set; }
        public string Title { get; set; } = "";
        public string PriceModel { get; set; } = "";
        public decimal? PriceAmount { get; set; }
        public int? SkillId { get; set; }
    }

    private sealed class RawRuleRow
    {
        public int ProviderUserId { get; set; }
        public int DayOfWeek { get; set; }
        public int StartMinute { get; set; }
        public int EndMinute { get; set; }
    }

    private sealed class RawExceptionRow
    {
        public int ProviderUserId { get; set; }
        public DateTime StartsAtUtc { get; set; }
        public DateTime EndsAtUtc { get; set; }
        public bool IsAvailable { get; set; }
    }

    private sealed class RawJobIntervalRow
    {
        public int ProviderUserId { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
    }
    #endregion
}
