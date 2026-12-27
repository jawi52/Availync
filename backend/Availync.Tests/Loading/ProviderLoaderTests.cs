using Availync.Core.Models;
using Availync.Data;
using Availync.Data.Loading;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.Loading;

[Collection("DatabaseIntegrationTests")]
[Trait("Category", "DatabaseIntegration")]
public class ProviderLoaderTests : IAsyncLifetime
{
    private readonly string _connectionString;
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly ProviderLoader _loader;

    private const int TestProviderUserId = 888801;
    private const int TestCustomerUserId = 888802;
    private const int TestDraftProviderUserId = 888803;

    public ProviderLoaderTests()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<ProviderLoaderTests>()
            .Build();

        _connectionString = config.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";

        _connectionFactory = new SqlConnectionFactory(_connectionString);
        _loader = new ProviderLoader(_connectionFactory);
    }

    public async Task InitializeAsync()
    {
        await CleanupTestDataAsync();
        await SeedCompleteTestProviderAsync();
    }

    public async Task DisposeAsync()
    {
        await CleanupTestDataAsync();
    }

    [Fact]
    public async Task LoadAllAsync_MapsAllProviderPropertiesAccurately()
    {

        var providers = await _loader.LoadAllAsync();

        Assert.NotEmpty(providers);
        var provider = providers.FirstOrDefault(p => p.Id == TestProviderUserId);
        Assert.NotNull(provider);

        Assert.Equal("Jawad Pro Electrician", provider.Name);
        Assert.Equal(31.4697, provider.Latitude, precision: 4);
        Assert.Equal(74.2728, provider.Longitude, precision: 4);
        Assert.Equal(15.5, provider.ServiceRadiusKm, precision: 1);
        Assert.Equal(8, provider.ClaimedExperienceYears);
        Assert.Equal(1, provider.PortfolioCount);

        Assert.True(provider.Services.ContainsKey(1));
        var service = provider.Services[1];
        Assert.Equal("Expert Home Wiring", service.Title);
        Assert.Equal(PricingModel.Fixed, service.PriceModel);
        Assert.Equal(3500.00m, service.PriceAmount);
        Assert.Contains(1, service.SkillIds);
        Assert.Contains(2, service.SkillIds);

        Assert.Single(provider.WeeklyRules);
        var rule = provider.WeeklyRules[0];
        Assert.Equal(1, rule.DayOfWeek);
        Assert.Equal(540, rule.StartMinute);
        Assert.Equal(1020, rule.EndMinute);

        Assert.Single(provider.Exceptions);
        var exc = provider.Exceptions[0];
        Assert.Equal(new DateTime(2030, 5, 10, 8, 0, 0, DateTimeKind.Utc), exc.StartsAtUtc);
        Assert.Equal(new DateTime(2030, 5, 10, 16, 0, 0, DateTimeKind.Utc), exc.EndsAtUtc);
        Assert.False(exc.IsAvailable);

        Assert.Single(provider.BookedJobs);
        var jobInterval = provider.BookedJobs[0];
        Assert.Equal(new DateTime(2030, 6, 1, 10, 0, 0, DateTimeKind.Utc), jobInterval.Start);
        Assert.Equal(new DateTime(2030, 6, 1, 12, 0, 0, DateTimeKind.Utc), jobInterval.End);
    }

    [Fact]
    public async Task LoadOneAsync_ReturnsActiveProvider_AndNullForNonExistentOrDraft()
    {

        var active = await _loader.LoadOneAsync(TestProviderUserId);
        Assert.NotNull(active);
        Assert.Equal(TestProviderUserId, active.Id);
        Assert.Equal("Jawad Pro Electrician", active.Name);
        Assert.True(active.Services.ContainsKey(1));

        var nonExistent = await _loader.LoadOneAsync(999999);
        Assert.Null(nonExistent);

        var draft = await _loader.LoadOneAsync(TestDraftProviderUserId);
        Assert.Null(draft);
    }

    private async Task SeedCompleteTestProviderAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        const string insertUsersSql = @"
            SET IDENTITY_INSERT AspNetUsers ON;
            INSERT INTO AspNetUsers (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                                     PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed,
                                     TwoFactorEnabled, LockoutEnabled, AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
            VALUES
                (@ProviderId, 'jawad_provider', 'JAWAD_PROVIDER', 'provider@test.local', 'PROVIDER@TEST.LOCAL', 1,
                 'hash', 'stamp1', 'stamp2', 0, 0, 0, 0, 'Jawad Pro Electrician', 1, SYSUTCDATETIME()),
                (@CustomerId, 'jawad_customer', 'JAWAD_CUSTOMER', 'customer@test.local', 'CUSTOMER@TEST.LOCAL', 1,
                 'hash', 'stamp3', 'stamp4', 0, 0, 0, 0, 'Jawad Test Customer', 1, SYSUTCDATETIME()),
                (@DraftProviderId, 'jawad_draft', 'JAWAD_DRAFT', 'draft@test.local', 'DRAFT@TEST.LOCAL', 1,
                 'hash', 'stamp5', 'stamp6', 0, 0, 0, 0, 'Jawad Draft Provider', 1, SYSUTCDATETIME());
            SET IDENTITY_INSERT AspNetUsers OFF;
        ";
        await conn.ExecuteAsync(insertUsersSql, new { ProviderId = TestProviderUserId, CustomerId = TestCustomerUserId, DraftProviderId = TestDraftProviderUserId });

        const string insertProfilesSql = @"
            INSERT INTO ProviderProfiles (user_id, bio, claimed_experience_years, area_id, address_text, latitude, longitude, service_radius_km, profile_status)
            VALUES
                (@ProviderId, 'Expert residential electrician', 8, 1, 'Johar Town Phase 1', 31.4697, 74.2728, 15.5, 'Active'),
                (@DraftProviderId, 'New draft technician', 2, 1, 'Johar Town Phase 2', 31.4690, 74.2720, 10.0, 'Draft');
        ";
        await conn.ExecuteAsync(insertProfilesSql, new { ProviderId = TestProviderUserId, DraftProviderId = TestDraftProviderUserId });

        const string insertServiceSql = @"
            INSERT INTO ProviderServices (provider_user_id, category_id, title, price_model, price_amount, is_active)
            VALUES (@ProviderId, 1, 'Expert Home Wiring', 'Fixed', 3500.00, 1);
            SELECT SCOPE_IDENTITY();
        ";
        var serviceId = await conn.ExecuteScalarAsync<int>(insertServiceSql, new { ProviderId = TestProviderUserId });

        const string insertSkillsSql = @"
            INSERT INTO ProviderServiceSkills (provider_service_id, skill_id)
            VALUES (@ServiceId, 1), (@ServiceId, 2);
        ";
        await conn.ExecuteAsync(insertSkillsSql, new { ServiceId = serviceId });

        const string insertRulesSql = @"
            INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
            VALUES (@ProviderId, 1, 540, 1020);
        ";
        await conn.ExecuteAsync(insertRulesSql, new { ProviderId = TestProviderUserId });

        const string insertExceptionsSql = @"
            INSERT INTO ProviderAvailabilityExceptions (provider_user_id, starts_at_utc, ends_at_utc, is_available, reason)
            VALUES (@ProviderId, '2030-05-10T08:00:00', '2030-05-10T16:00:00', 0, 'Personal day');
        ";
        await conn.ExecuteAsync(insertExceptionsSql, new { ProviderId = TestProviderUserId });

        const string insertPortfolioSql = @"
            INSERT INTO PortfolioItems (provider_user_id, title, media_url)
            VALUES (@ProviderId, 'Completed Villa Wiring', 'https://availync.local/portfolio/1.jpg');
        ";
        await conn.ExecuteAsync(insertPortfolioSql, new { ProviderId = TestProviderUserId });

        const string insertRequestSql = @"
            INSERT INTO ServiceRequests (customer_user_id, provider_service_id, description, latitude, longitude, location_source, status)
            VALUES (@CustomerId, @ServiceId, 'Need full inverter backup wiring', 31.4700, 74.2750, 'GPS', 'Accepted');
            SELECT SCOPE_IDENTITY();
        ";
        var requestId = await conn.ExecuteScalarAsync<int>(insertRequestSql, new { CustomerId = TestCustomerUserId, ServiceId = serviceId });

        const string insertOfferSql = @"
            INSERT INTO RequestOffers (request_id, offered_by_user_id, price_amount, proposed_start_utc, proposed_end_utc, scope_description, status, resolved_by_user_id, resolved_at_utc)
            VALUES (@RequestId, @ProviderId, 3500.00, '2030-06-01T10:00:00', '2030-06-01T12:00:00', 'Scope confirmed', 'Accepted', @CustomerId, SYSUTCDATETIME());
            SELECT SCOPE_IDENTITY();
        ";
        var offerId = await conn.ExecuteScalarAsync<int>(insertOfferSql, new { RequestId = requestId, ProviderId = TestProviderUserId, CustomerId = TestCustomerUserId });

        const string insertJobSql = @"
            INSERT INTO Jobs (request_id, accepted_offer_id, status)
            VALUES (@RequestId, @OfferId, 'Accepted');
        ";
        await conn.ExecuteAsync(insertJobSql, new { RequestId = requestId, OfferId = offerId });
    }

    private async Task CleanupTestDataAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        const string cleanupSql = @"
            ALTER TABLE JobStatusHistory DISABLE TRIGGER TR_JobStatusHistory_AppendOnly;
            DELETE FROM JobStatusHistory WHERE changed_by_user_id IN (@PId, @CId, @DId);
            ALTER TABLE JobStatusHistory ENABLE TRIGGER TR_JobStatusHistory_AppendOnly;

            DELETE FROM NotificationOutbox WHERE recipient_user_id IN (@PId, @CId, @DId);
            DELETE FROM Notifications WHERE recipient_user_id IN (@PId, @CId, @DId);
            DELETE FROM NotificationPreferences WHERE user_id IN (@PId, @CId, @DId);
            DELETE FROM ConversationReports WHERE reported_by_user_id IN (@PId, @CId, @DId) OR conversation_id IN (SELECT conversation_id FROM Conversations WHERE customer_user_id IN (@PId, @CId, @DId) OR provider_user_id IN (@PId, @CId, @DId));
            DELETE FROM Conversations WHERE customer_user_id IN (@PId, @CId, @DId) OR provider_user_id IN (@PId, @CId, @DId);

            DELETE FROM JobDestinationSnapshots WHERE job_id IN (SELECT job_id FROM Jobs WHERE accepted_offer_id IN (SELECT offer_id FROM RequestOffers WHERE offered_by_user_id IN (@PId, @CId, @DId)));
            DELETE FROM Jobs WHERE accepted_offer_id IN (SELECT offer_id FROM RequestOffers WHERE offered_by_user_id IN (@PId, @CId, @DId));
            DELETE FROM RequestOffers WHERE offered_by_user_id IN (@PId, @CId, @DId) OR resolved_by_user_id IN (@PId, @CId, @DId);
            DELETE FROM ServiceRequests WHERE customer_user_id IN (@PId, @CId, @DId);

            DELETE FROM PortfolioItems WHERE provider_user_id IN (@PId, @CId, @DId);
            DELETE FROM ProviderAvailabilityExceptions WHERE provider_user_id IN (@PId, @CId, @DId);
            DELETE FROM ProviderAvailabilityRules WHERE provider_user_id IN (@PId, @CId, @DId);
            DELETE FROM ProviderServiceSkills WHERE provider_service_id IN (SELECT provider_service_id FROM ProviderServices WHERE provider_user_id IN (@PId, @CId, @DId));
            DELETE FROM ProviderServices WHERE provider_user_id IN (@PId, @CId, @DId);
            DELETE FROM ProviderProfiles WHERE user_id IN (@PId, @CId, @DId);

            DELETE FROM AspNetUsers WHERE Id IN (@PId, @CId, @DId);
        ";

        await conn.ExecuteAsync(cleanupSql, new { PId = TestProviderUserId, CId = TestCustomerUserId, DId = TestDraftProviderUserId });
    }
}

// Integration-tests search-snapshot loading of active providers, listings, schedules, and busy intervals.
