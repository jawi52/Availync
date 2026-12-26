using Availync.Data;
using Availync.Data.Catalogue;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.Catalogue;

[Collection("DatabaseIntegrationTests")]
[Trait("Category", "DatabaseIntegration")]
public sealed class ProviderListingRepositoryTests : IAsyncLifetime
{
    private const int ProviderId = 777201;

    private readonly string _connectionString;
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly ProviderListingRepository _repository;

    private int _categoryA;
    private int _categoryB;
    private int _skillA;
    private int _skillB;

    public ProviderListingRepositoryTests()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<ProviderListingRepositoryTests>()
            .Build();

        _connectionString = config.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";

        _connectionFactory = new SqlConnectionFactory(_connectionString);
        _repository = new ProviderListingRepository(_connectionFactory);
    }

    public async Task InitializeAsync()
    {
        await CleanupAsync();
        await SeedProviderAsync();
        await SeedCatalogueAsync();
    }

    public async Task DisposeAsync()
    {
        await CleanupAsync();
    }

    [Fact]
    public async Task GetProfile_ReturnsNullWhenProviderHasNoSavedProfile()
    {
        var repository = new ProviderCatalogueRepository(_connectionFactory);

        var profile = await repository.GetProfileAsync(ProviderId + 100);

        Assert.Null(profile);
    }

    [Fact]
    public async Task GetProfile_ReturnsTheProvidersSavedProfileAndStatus()
    {
        var repository = new ProviderCatalogueRepository(_connectionFactory);

        var profile = await repository.GetProfileAsync(ProviderId);

        Assert.NotNull(profile);
        Assert.Equal(ProviderId, profile.ProviderUserId);
        Assert.Equal("Draft", profile.ProfileStatus);
        Assert.Equal("Integration test profile", profile.Bio);
        Assert.Equal(10m, profile.ServiceRadiusKm);
    }

    [Fact]
    public async Task CreateListing_RejectsSecondListingForSameCategory()
    {
        var first = CreateModel(_categoryA);

        var firstId = await _repository.CreateListingAsync(
            ProviderId,
            first);

        Assert.True(firstId > 0);

        var exception = await Assert.ThrowsAsync<SqlException>(
            () => _repository.CreateListingAsync(
                ProviderId,
                CreateModel(_categoryA)));

        Assert.Contains(exception.Number, new[] { 2601, 2627 });
    }

    [Fact]
    public async Task CreateListing_AllowsQuotePricingWithoutAmount()
    {
        var model = new ProviderListingWriteModel(
            _categoryA,
            "Consultation service",
            "Price provided after consultation",
            "Quote",
            null,
            true,
            new[] { _skillA });

        var listingId = await _repository.CreateListingAsync(
            ProviderId,
            model);

        Assert.True(listingId > 0);

        var listings = await _repository.GetListingsAsync(ProviderId);
        var listing = Assert.Single(listings);

        Assert.Equal(listingId, listing.Id);
        Assert.Equal("Quote", listing.PriceModel);
        Assert.Null(listing.PriceAmount);
        Assert.Contains(listing.Skills, skill => skill.Id == _skillA);
    }

    [Fact]
    public async Task CreateListing_RejectsSkillFromDifferentCategory()
    {
        var model = CreateModel(
            _categoryA,
            skillIds: new[] { _skillB });

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => _repository.CreateListingAsync(ProviderId, model));

        Assert.Contains(
            "do not belong to this category",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateListing_RejectsMissingPriceForFixedPricing()
    {
        var model = new ProviderListingWriteModel(
            _categoryA,
            "Fixed-price service",
            null,
            "Fixed",
            null,
            true,
            Array.Empty<int>());

        await Assert.ThrowsAsync<ArgumentException>(
            () => _repository.CreateListingAsync(ProviderId, model));
    }

    [Fact]
    public async Task CreateAndDeleteListing_SynchronizeProviderProfileStatus()
    {

        await using (var setupConnection = _connectionFactory.Create())
        {
            await setupConnection.ExecuteAsync("INSERT INTO dbo.ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute) VALUES (@ProviderId, 1, 540, 1020);", new { ProviderId });
        }

        var listingId = await _repository.CreateListingAsync(
            ProviderId,
            CreateModel(_categoryA));

        await using var connection = _connectionFactory.Create();

        var activeStatus = await connection.QuerySingleAsync<string>(
            """
            SELECT profile_status
            FROM dbo.ProviderProfiles
            WHERE user_id = @ProviderId;
            """,
            new { ProviderId });

        Assert.Equal("Active", activeStatus);

        var deleted = await _repository.DeleteListingAsync(
            ProviderId,
            listingId);

        Assert.True(deleted);

        var draftStatus = await connection.QuerySingleAsync<string>(
            """
            SELECT profile_status
            FROM dbo.ProviderProfiles
            WHERE user_id = @ProviderId;
            """,
            new { ProviderId });

        Assert.Equal("Draft", draftStatus);
    }

    [Fact]
    public async Task UpdateListing_CannotUpdateAnotherProvidersListing()
    {
                await SeedProviderAsync(ProviderId + 1);
        var listingId = await _repository.CreateListingAsync(
            ProviderId,
            CreateModel(_categoryA));

        var updated = await _repository.UpdateListingAsync(
            ProviderId + 1,
            listingId,
            CreateModel(_categoryA));

        Assert.False(updated);
    }

    private static ProviderListingWriteModel CreateModel(
        int categoryId,
        IReadOnlyList<int>? skillIds = null)
    {
        return new ProviderListingWriteModel(
            categoryId,
            "Test service",
            "Integration test listing",
            "Fixed",
            1500m,
            true,
            skillIds ?? Array.Empty<int>());
    }

    private async Task SeedProviderAsync(int providerId = ProviderId)
    {
        await using var connection = _connectionFactory.Create();

        await connection.ExecuteAsync(
            """
            SET IDENTITY_INSERT dbo.AspNetUsers ON;

            INSERT INTO dbo.AspNetUsers
            (
                Id,
                UserName,
                NormalizedUserName,
                Email,
                NormalizedEmail,
                EmailConfirmed,
                PasswordHash,
                SecurityStamp,
                ConcurrencyStamp,
                PhoneNumber,
                PhoneNumberConfirmed,
                TwoFactorEnabled,
                LockoutEnabled,
                AccessFailedCount,
                DisplayName,
                IsActive,
                CreatedAtUtc
            )
            VALUES
            (
                @ProviderId,
                @UserName,
                @UserName,
                @Email,
                @Email,
                1,
                NULL,
                NEWID(),
                NEWID(),
                NULL,
                0,
                0,
                1,
                0,
                'A3 Integration Test Provider',
                1,
                SYSUTCDATETIME()
            );

            SET IDENTITY_INSERT dbo.AspNetUsers OFF;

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
                @ProviderId,
                'Integration test profile',
                2,
                NULL,
                'Test address',
                31.5204,
                74.3587,
                10,
                'Draft',
                SYSUTCDATETIME(),
                SYSUTCDATETIME()
            );
            """,
            new { ProviderId = providerId, UserName = $"a3-test-{providerId}", Email = $"a3-test-{providerId}@example.com" });
    }

    private async Task SeedCatalogueAsync()
    {
        await using var connection = _connectionFactory.Create();

        var suffix = Guid.NewGuid().ToString("N");

        _categoryA = await connection.ExecuteScalarAsync<int>(
            """
            INSERT INTO dbo.ServiceCategories
                (name, slug, is_active)
            OUTPUT INSERTED.category_id
            VALUES
                (@Name, @Slug, 1);
            """,
            new
            {
                Name = $"A3 Category A {suffix}",
                Slug = $"a3-category-a-{suffix}"
            });

        _categoryB = await connection.ExecuteScalarAsync<int>(
            """
            INSERT INTO dbo.ServiceCategories
                (name, slug, is_active)
            OUTPUT INSERTED.category_id
            VALUES
                (@Name, @Slug, 1);
            """,
            new
            {
                Name = $"A3 Category B {suffix}",
                Slug = $"a3-category-b-{suffix}"
            });

        _skillA = await connection.ExecuteScalarAsync<int>(
            """
            INSERT INTO dbo.Skills (name, slug, is_active)
            OUTPUT INSERTED.skill_id
            VALUES (@Name, @Slug, 1);
            """,
            new
            {
                Name = $"A3 Skill A {suffix}",
                Slug = $"a3-skill-a-{suffix}"
            });

        _skillB = await connection.ExecuteScalarAsync<int>(
            """
            INSERT INTO dbo.Skills (name, slug, is_active)
            OUTPUT INSERTED.skill_id
            VALUES (@Name, @Slug, 1);
            """,
            new
            {
                Name = $"A3 Skill B {suffix}",
                Slug = $"a3-skill-b-{suffix}"
            });

        await connection.ExecuteAsync(
            """
            INSERT INTO dbo.CategorySkills (category_id, skill_id)
            VALUES
                (@CategoryA, @SkillA),
                (@CategoryB, @SkillB);
            """,
            new
            {
                CategoryA = _categoryA,
                CategoryB = _categoryB,
                SkillA = _skillA,
                SkillB = _skillB
            });
    }

    private async Task CleanupAsync()
    {
        await using var connection = _connectionFactory.Create();

        await connection.ExecuteAsync(
            """
            DELETE pss
            FROM dbo.ProviderServiceSkills pss
            INNER JOIN dbo.ProviderServices ps
                ON ps.provider_service_id = pss.provider_service_id
            WHERE ps.provider_user_id IN @ProviderIds;

            DELETE FROM dbo.ProviderServices
            WHERE provider_user_id IN @ProviderIds;

            DELETE FROM dbo.ProviderProfiles
            WHERE user_id IN @ProviderIds;

            DELETE FROM dbo.AspNetUsers
            WHERE Id IN @ProviderIds;

            DELETE FROM dbo.CategorySkills
            WHERE category_id IN
            (
                SELECT category_id
                FROM dbo.ServiceCategories
                WHERE slug LIKE 'a3-category-%'
            );

            DELETE FROM dbo.Skills
            WHERE slug LIKE 'a3-skill-%';

            DELETE FROM dbo.ServiceCategories
            WHERE slug LIKE 'a3-category-%';
            """,
            new { ProviderIds = new[] { ProviderId, ProviderId + 1 } });
    }
}

// Integration-tests provider service listing persistence and skill constraints against SQL Server LocalDB.
