using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Availync.Data.Availability;

public sealed class AvailabilityRepository : IAvailabilityRepository
{
    private readonly ISqlConnectionFactory _connectionFactory;

    public AvailabilityRepository(ISqlConnectionFactory connectionFactory) =>
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));

    public async Task<IReadOnlyList<WeeklyRuleDto>> GetRulesAsync(int providerUserId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
SELECT CAST(day_of_week AS int) AS DayOfWeek, CAST(start_minute AS int) AS StartMinute, CAST(end_minute AS int) AS EndMinute
FROM ProviderAvailabilityRules
WHERE provider_user_id = @ProviderUserId
ORDER BY day_of_week, start_minute, end_minute;";
        await using var connection = _connectionFactory.Create();
        await connection.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<WeeklyRuleDto>(new CommandDefinition(sql, new { ProviderUserId = providerUserId }, cancellationToken: cancellationToken));
        return rows.AsList();
    }

    public async Task ReplaceRulesAsync(int providerUserId, IReadOnlyCollection<WeeklyRuleDto> rules, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rules);
        await using var connection = _connectionFactory.Create();
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        try
        {

            var providerExists = await connection.ExecuteScalarAsync<int?>(new CommandDefinition(
                "SELECT user_id FROM ProviderProfiles WITH (UPDLOCK, HOLDLOCK) WHERE user_id = @ProviderUserId;",
                new { ProviderUserId = providerUserId }, transaction, cancellationToken: cancellationToken));
            if (providerExists is null)
                throw new ProviderProfileNotFoundException(providerUserId);

            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM ProviderAvailabilityRules WHERE provider_user_id = @ProviderUserId;",
                new { ProviderUserId = providerUserId }, transaction, cancellationToken: cancellationToken));

            if (rules.Count > 0)
            {
                const string insertSql = @"
INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
VALUES (@ProviderUserId, @DayOfWeek, @StartMinute, @EndMinute);";
                await connection.ExecuteAsync(new CommandDefinition(insertSql,
                    rules.Select(rule => new { ProviderUserId = providerUserId, rule.DayOfWeek, rule.StartMinute, rule.EndMinute }),
                    transaction, cancellationToken: cancellationToken));
            }

            const string syncStatusSql = @"
UPDATE dbo.ProviderProfiles
SET profile_status = CASE
    WHEN profile_status = 'Suspended' THEN 'Suspended'
    WHEN EXISTS (SELECT 1 FROM dbo.ProviderServices WHERE provider_user_id = @ProviderUserId AND is_active = 1)
     AND EXISTS (SELECT 1 FROM dbo.ProviderAvailabilityRules WHERE provider_user_id = @ProviderUserId) THEN 'Active'
    ELSE 'Draft' END,
    updated_at = SYSUTCDATETIME()
WHERE user_id = @ProviderUserId;";
            await connection.ExecuteAsync(new CommandDefinition(syncStatusSql,
                new { ProviderUserId = providerUserId }, transaction, cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
        }
        catch (SqlException ex) when (IsUniqueConstraintViolation(ex))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw new DuplicateAvailabilityException("A duplicate weekly availability rule was rejected by the database.", ex);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<IReadOnlyList<AvailabilityExceptionDto>> GetExceptionsAsync(
        int providerUserId, DateTime? fromUtc = null, DateTime? toUtc = null, CancellationToken cancellationToken = default)
    {
        const string sql = @"
SELECT exception_id AS ExceptionId, starts_at_utc AS StartsAtUtc, ends_at_utc AS EndsAtUtc,
       is_available AS IsAvailable, reason AS Reason
FROM ProviderAvailabilityExceptions
WHERE provider_user_id = @ProviderUserId
  AND (@FromUtc IS NULL OR ends_at_utc > @FromUtc)
  AND (@ToUtc IS NULL OR starts_at_utc < @ToUtc)
ORDER BY starts_at_utc, exception_id;";
        await using var connection = _connectionFactory.Create();
        await connection.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<AvailabilityExceptionDto>(new CommandDefinition(sql,
            new { ProviderUserId = providerUserId, FromUtc = fromUtc, ToUtc = toUtc }, cancellationToken: cancellationToken));
        return rows.AsList();
    }

    public async Task<int> AddExceptionAsync(int providerUserId, CreateAvailabilityExceptionCommand command, CancellationToken cancellationToken = default)
    {
        const string sql = @"
INSERT INTO ProviderAvailabilityExceptions
    (provider_user_id, starts_at_utc, ends_at_utc, is_available, reason)
VALUES (@ProviderUserId, @StartsAtUtc, @EndsAtUtc, @IsAvailable, @Reason);
SELECT CAST(SCOPE_IDENTITY() AS int);";

        await using var connection = _connectionFactory.Create();
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        try
        {
            var providerExists = await connection.ExecuteScalarAsync<int?>(new CommandDefinition(
                "SELECT user_id FROM ProviderProfiles WITH (UPDLOCK, HOLDLOCK) WHERE user_id = @ProviderUserId;",
                new { ProviderUserId = providerUserId }, transaction, cancellationToken: cancellationToken));

            if (providerExists is null)
                throw new ProviderProfileNotFoundException(providerUserId);

            var id = await connection.ExecuteScalarAsync<int>(new CommandDefinition(sql,
                new { ProviderUserId = providerUserId, command.StartsAtUtc, command.EndsAtUtc, command.IsAvailable, command.Reason },
                transaction, cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            return id;
        }
        catch (SqlException ex) when (IsUniqueConstraintViolation(ex))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw new DuplicateAvailabilityException("An identical availability exception already exists.", ex);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<bool> DeleteExceptionAsync(int providerUserId, int exceptionId, CancellationToken cancellationToken = default)
    {
        const string sql = @"
DELETE FROM ProviderAvailabilityExceptions
WHERE exception_id = @ExceptionId AND provider_user_id = @ProviderUserId;";
        await using var connection = _connectionFactory.Create();
        await connection.OpenAsync(cancellationToken);
        var affected = await connection.ExecuteAsync(new CommandDefinition(sql,
            new { ProviderUserId = providerUserId, ExceptionId = exceptionId }, cancellationToken: cancellationToken));
        return affected == 1;
    }

    public async Task<ProviderAvailabilityDto?> GetAvailabilityAsync(
        int providerUserId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = _connectionFactory.Create();
        await connection.OpenAsync(cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        const string providerSql = "SELECT user_id FROM ProviderProfiles WITH (HOLDLOCK) WHERE user_id = @ProviderUserId;";
        var exists = await connection.ExecuteScalarAsync<int?>(new CommandDefinition(providerSql,
            new { ProviderUserId = providerUserId }, transaction, cancellationToken: cancellationToken));
        if (exists is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        const string rulesSql = @"
SELECT CAST(day_of_week AS int) AS DayOfWeek, CAST(start_minute AS int) AS StartMinute, CAST(end_minute AS int) AS EndMinute
FROM ProviderAvailabilityRules WHERE provider_user_id = @ProviderUserId
ORDER BY day_of_week, start_minute;";
        const string exceptionsSql = @"
SELECT exception_id AS ExceptionId, starts_at_utc AS StartsAtUtc, ends_at_utc AS EndsAtUtc,
       is_available AS IsAvailable, reason AS Reason
FROM ProviderAvailabilityExceptions
WHERE provider_user_id = @ProviderUserId AND ends_at_utc > @FromUtc AND starts_at_utc < @ToUtc
ORDER BY starts_at_utc;";

        const string bookedJobsSql = @"
SELECT ro.proposed_start_utc AS StartsAtUtc, ro.proposed_end_utc AS EndsAtUtc
FROM dbo.Jobs j
INNER JOIN dbo.ServiceRequests sr ON sr.request_id = j.request_id
INNER JOIN dbo.ProviderServices ps ON ps.provider_service_id = sr.provider_service_id
INNER JOIN dbo.RequestOffers ro ON ro.offer_id = j.accepted_offer_id
WHERE ps.provider_user_id = @ProviderUserId
  AND j.status IN ('Accepted', 'InProgress')
  AND ro.proposed_end_utc > @FromUtc
  AND ro.proposed_start_utc < @ToUtc
UNION ALL
SELECT si.proposed_start_utc AS StartsAtUtc, si.proposed_end_utc AS EndsAtUtc
FROM dbo.ServiceInspections si
WHERE si.provider_user_id = @ProviderUserId
  AND si.status IN ('Accepted', 'InProgress')
  AND si.proposed_end_utc > @FromUtc
  AND si.proposed_start_utc < @ToUtc
ORDER BY StartsAtUtc;";

        var parameters = new { ProviderUserId = providerUserId, FromUtc = fromUtc, ToUtc = toUtc };
        var rules = await connection.QueryAsync<WeeklyRuleDto>(new CommandDefinition(rulesSql, parameters, transaction, cancellationToken: cancellationToken));
        var exceptions = await connection.QueryAsync<AvailabilityExceptionDto>(new CommandDefinition(exceptionsSql, parameters, transaction, cancellationToken: cancellationToken));
        var bookedJobs = await connection.QueryAsync<BookedJobIntervalDto>(new CommandDefinition(bookedJobsSql, parameters, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return new ProviderAvailabilityDto(rules.AsList(), exceptions.AsList(), bookedJobs.AsList());
    }

    private static bool IsUniqueConstraintViolation(SqlException exception) =>
        exception.Number is 2601 or 2627;
}

public sealed class ProviderProfileNotFoundException(int providerUserId)
    : Exception($"Provider profile {providerUserId} was not found.");

public sealed class DuplicateAvailabilityException(string message, Exception innerException)
    : Exception(message, innerException);

// Persists provider schedules and loads overlapping booked jobs alongside rules and exceptions.
