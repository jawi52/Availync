using Availync.Data;
using Availync.Data.Catalogue;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.Catalogue;

[Collection("DatabaseIntegrationTests")]
[Trait("Category", "DatabaseIntegration")]
public sealed class PublicProviderProfileRepositoryTests : IAsyncLifetime
{
    private const int ActiveVerifiedId = 779201;
    private const int InactiveUserId = 779202;
    private const int UnconfirmedUserId = 779203;
    private const int SuspendedProfileId = 779204;

    private static readonly int[] AllTestUsers =
    [
        ActiveVerifiedId,
        InactiveUserId,
        UnconfirmedUserId,
        SuspendedProfileId
    ];

    private readonly string _connectionString;
    private readonly PublicProviderProfileRepository _repository;

    public PublicProviderProfileRepositoryTests()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<PublicProviderProfileRepositoryTests>()
            .AddEnvironmentVariables()
            .Build();

        _connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? config.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";

        _repository = new PublicProviderProfileRepository(new SqlConnectionFactory(_connectionString));
    }

    public async Task InitializeAsync()
    {
        await CleanupAsync();
        await SeedAsync();
    }

    public async Task DisposeAsync()
    {
        await CleanupAsync();
    }

    [Fact]
    public async Task GetPublicProfileAsync_ReturnsProfile_WhenActiveAndVerified()
    {
        var profile = await _repository.GetPublicProfileAsync(ActiveVerifiedId);

        Assert.NotNull(profile);
        Assert.Equal(ActiveVerifiedId, profile!.ProviderId);
        Assert.Equal("Active Verified Provider", profile.DisplayName);
    }

    [Fact]
    public async Task GetPublicProfileAsync_ReturnsNull_WhenUserIsInactive()
    {
        var profile = await _repository.GetPublicProfileAsync(InactiveUserId);

        Assert.Null(profile);
    }

    [Fact]
    public async Task GetPublicProfileAsync_ReturnsNull_WhenEmailIsUnconfirmed()
    {
        var profile = await _repository.GetPublicProfileAsync(UnconfirmedUserId);

        Assert.Null(profile);
    }

    [Fact]
    public async Task GetPublicProfileAsync_ReturnsNull_WhenProfileIsNotActive()
    {
        var profile = await _repository.GetPublicProfileAsync(SuspendedProfileId);

        Assert.Null(profile);
    }

    private async Task SeedAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        await conn.ExecuteAsync("""
            SET IDENTITY_INSERT AspNetUsers ON;
            INSERT INTO AspNetUsers (
                Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed,
                TwoFactorEnabled, LockoutEnabled, AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
            VALUES
                (779201, 'pub_ok', 'PUB_OK', 'pub_ok@test.availync', 'PUB_OK@TEST.AVAILYNC', 1, 'h', 's1', 'c1', 0, 0, 0, 0, 'Active Verified Provider', 1, SYSUTCDATETIME()),
                (779202, 'pub_inact', 'PUB_INACT', 'pub_inact@test.availync', 'PUB_INACT@TEST.AVAILYNC', 1, 'h', 's2', 'c2', 0, 0, 0, 0, 'Inactive User Provider', 0, SYSUTCDATETIME()),
                (779203, 'pub_unconf', 'PUB_UNCONF', 'pub_unconf@test.availync', 'PUB_UNCONF@TEST.AVAILYNC', 0, 'h', 's3', 'c3', 0, 0, 0, 0, 'Unconfirmed User Provider', 1, SYSUTCDATETIME()),
                (779204, 'pub_susp', 'PUB_SUSP', 'pub_susp@test.availync', 'PUB_SUSP@TEST.AVAILYNC', 1, 'h', 's4', 'c4', 0, 0, 0, 0, 'Suspended Profile Provider', 1, SYSUTCDATETIME());
            SET IDENTITY_INSERT AspNetUsers OFF;

            INSERT INTO ProviderProfiles (user_id, bio, area_id, address_text, latitude, longitude, service_radius_km, claimed_experience_years, profile_status)
            VALUES
                (779201, 'Active verified bio', 1, 'Gulberg III', 31.5204, 74.3587, 15.0, 5, 'Active'),
                (779202, 'Inactive bio', 1, 'Gulberg III', 31.5204, 74.3587, 15.0, 5, 'Active'),
                (779203, 'Unconfirmed bio', 1, 'Gulberg III', 31.5204, 74.3587, 15.0, 5, 'Active'),
                (779204, 'Suspended bio', 1, 'Gulberg III', 31.5204, 74.3587, 15.0, 5, 'Suspended');
            """);
    }

    private async Task CleanupAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        await conn.ExecuteAsync("""
            DELETE FROM ProviderProfiles WHERE user_id IN @Ids;
            DELETE FROM AspNetUsers WHERE Id IN @Ids;
            """, new { Ids = AllTestUsers });
    }
}
