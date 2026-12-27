using Availync.Data;
using Availync.Data.Availability;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.AvailabilityApi;

[Collection("DatabaseIntegrationTests")]
[Trait("Category", "DatabaseIntegration")]
public sealed class AvailabilityRepositoryIntegrationTests : IAsyncLifetime
{
    private const int ProviderId = 779901;
    private readonly string _connectionString;
    private readonly AvailabilityRepository _repository;

    public AvailabilityRepositoryIntegrationTests()
    {
        var configuration = new ConfigurationBuilder().AddUserSecrets<AvailabilityRepositoryIntegrationTests>().Build();
        _connectionString = configuration.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";
        _repository = new AvailabilityRepository(new SqlConnectionFactory(_connectionString));
    }

    public async Task InitializeAsync()
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await connection.ExecuteAsync("DELETE FROM ProviderAvailabilityExceptions WHERE provider_user_id=@Id; DELETE FROM ProviderAvailabilityRules WHERE provider_user_id=@Id; DELETE FROM ProviderProfiles WHERE user_id=@Id; DELETE FROM AspNetUsers WHERE Id=@Id;", new { Id = ProviderId });
        await connection.ExecuteAsync(@"
SET IDENTITY_INSERT AspNetUsers ON;
INSERT INTO AspNetUsers (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
 PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled,
 AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
VALUES (@Id, 'availtest779901', 'AVAILTEST779901', 'availtest779901@test.availync',
 'AVAILTEST779901@TEST.AVAILYNC', 1, 'hash', 'r3s', 'r3c', 0, 0, 0, 0, 'Availability Test', 1, SYSUTCDATETIME());
SET IDENTITY_INSERT AspNetUsers OFF;
INSERT INTO ProviderProfiles (user_id, bio, area_id, address_text, latitude, longitude, service_radius_km, claimed_experience_years, profile_status)
VALUES (@Id, 'R3 test', 1, 'Lahore', 31.5204, 74.3587, 10, 1, 'Active');", new { Id = ProviderId });
    }

    public async Task DisposeAsync()
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await connection.ExecuteAsync("DELETE FROM ProviderAvailabilityExceptions WHERE provider_user_id=@Id; DELETE FROM ProviderAvailabilityRules WHERE provider_user_id=@Id; DELETE FROM ProviderProfiles WHERE user_id=@Id; DELETE FROM AspNetUsers WHERE Id=@Id;", new { Id = ProviderId });
    }

    [Fact]
    public async Task ConcurrentReplacementOfSameRuleSet_LeavesExactlyOneCopy()
    {
        var rules = new[] { new WeeklyRuleDto(1, 540, 1020) };
        await Task.WhenAll(
            _repository.ReplaceRulesAsync(ProviderId, rules),
            _repository.ReplaceRulesAsync(ProviderId, rules));

        var saved = await _repository.GetRulesAsync(ProviderId);
        Assert.Equal(rules, saved);
    }

    [Fact]
    public async Task ReplacingRulesReplacesTheWholeSetRatherThanAppending()
    {
        await _repository.ReplaceRulesAsync(ProviderId, new[]
        {
            new WeeklyRuleDto(1, 540, 720),
            new WeeklyRuleDto(2, 600, 900)
        });
        await _repository.ReplaceRulesAsync(ProviderId, new[] { new WeeklyRuleDto(4, 480, 600) });

        var saved = await _repository.GetRulesAsync(ProviderId);
        Assert.Equal(new[] { new WeeklyRuleDto(4, 480, 600) }, saved);
    }

    [Fact]
    public async Task ExactDuplicateExceptionIsRejectedByUniqueIndex()
    {
        var start = DateTime.UtcNow.Date.AddDays(5).AddHours(8);
        var command = new CreateAvailabilityExceptionCommand(start, start.AddHours(1), true, "Extra slot");
        await _repository.AddExceptionAsync(ProviderId, command);
        await Assert.ThrowsAsync<DuplicateAvailabilityException>(
            () => _repository.AddExceptionAsync(ProviderId, command));
    }

    [Fact]
    public async Task ExceptionCanBeCreatedListedAndDeletedOnlyByOwningProviderKey()
    {
        var start = DateTime.UtcNow.Date.AddDays(3).AddHours(9);
        var id = await _repository.AddExceptionAsync(ProviderId,
            new CreateAvailabilityExceptionCommand(start, start.AddHours(2), false, "Test block"));
        Assert.True(id > 0);
        var rows = await _repository.GetExceptionsAsync(ProviderId, start, start.AddDays(1));
        Assert.Contains(rows, row => row.ExceptionId == id && !row.IsAvailable);
        Assert.False(await _repository.DeleteExceptionAsync(ProviderId + 1, id));
        Assert.Contains(await _repository.GetExceptionsAsync(ProviderId), row => row.ExceptionId == id);
        Assert.True(await _repository.DeleteExceptionAsync(ProviderId, id));
        Assert.False(await _repository.DeleteExceptionAsync(ProviderId, id));
    }

    [Fact]
    public async Task AddingExceptionForMissingProviderThrowsProviderProfileNotFoundException()
    {
        const int missingProviderId = 779902;
        var start = DateTime.UtcNow.Date.AddDays(7).AddHours(8);
        await Assert.ThrowsAsync<ProviderProfileNotFoundException>(() =>
            _repository.AddExceptionAsync(missingProviderId,
                new CreateAvailabilityExceptionCommand(start, start.AddHours(1), true, "Missing provider test")));
    }
}

// Integration-tests provider availability rules and exceptions against SQL Server LocalDB.
