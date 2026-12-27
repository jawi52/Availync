using Availync.Api.Services;
using Availync.Data;
using Availync.Data.Locations;
using Availync.Data.Marketplace;
using Availync.Data.Notifications;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Availync.Tests.LocationsAndAnnouncements;

[Collection("DatabaseIntegrationTests")]
[Trait("Category", "DatabaseIntegration")]
public class LocationsSnapshotsAndAnnouncementsTests : IAsyncLifetime
{
    private readonly string _connectionString;
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly LocationRepository _locations;
    private readonly NotificationRepository _notifications;
    private readonly AdminAnnouncementRepository _announcements;
    private readonly MarketplaceRepository _marketplace;

    private const int AdminUserId = 889001;
    private const int CustomerUserId = 889002;
    private const int ProviderUserId = 889003;
    private int _providerServiceId;

    public LocationsSnapshotsAndAnnouncementsTests()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<LocationsSnapshotsAndAnnouncementsTests>()
            .Build();

        _connectionString = config.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";

        _connectionFactory = new SqlConnectionFactory(_connectionString);
        _locations = new LocationRepository(_connectionFactory);
        _notifications = new NotificationRepository(_connectionFactory);
        _announcements = new AdminAnnouncementRepository(_connectionFactory, _notifications);
        _marketplace = new MarketplaceRepository(_connectionFactory, _notifications);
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
    public async Task LocationCatalogue_SeedsIdempotently_AndSupportsSearchAndReverseLookup()
    {
        await _locations.EnsureBaselineSeedAsync();
        await _locations.EnsureBaselineSeedAsync(); // idempotent

        var provinces = await _locations.GetByTypeAsync("Province");
        Assert.Contains(provinces, p => p.Name == "Punjab");
        Assert.Contains(provinces, p => p.Name == "Sindh");

        var pindi = await _locations.SearchAsync("Pindi");
        Assert.Contains(pindi, c => c.Name == "Rawalpindi");

        var nearest = await _locations.ReverseLookupAsync(31.5204, 74.3587);
        Assert.NotNull(nearest);
        Assert.Equal("Lahore", nearest!.Name);

        var meta = await _locations.GetMetadataAsync();
        Assert.True(meta.TotalLocations >= 10);
    }

    [Fact]
    public async Task AcceptOffer_CreatesImmutableJobDestinationSnapshot_AndOsrmFallbackWorks()
    {
        int requestId = await _marketplace.CreateRequestAsync(new CreateRequestCommand(
            CustomerUserId: CustomerUserId,
            ProviderServiceId: _providerServiceId,
            Description: "Snapshot test wiring",
            LocationLabel: "Model Town, Lahore",
            AddressText: "Block C, Model Town, Lahore",
            Latitude: 31.4839,
            Longitude: 74.3257,
            LocationSource: "Area",
            ScheduledStartUtc: DateTime.UtcNow.AddDays(3),
            ScheduledEndUtc: DateTime.UtcNow.AddDays(3).AddHours(2),
            BudgetMin: 1500m,
            BudgetMax: 3000m));

        var start = DateTime.UtcNow.Date.AddDays(4).AddHours(10);
        int offerId = await _marketplace.CreateOfferAsync(new CreateOfferCommand(
            requestId, ProviderUserId, 2000m, start, start.AddHours(2), "Standard service"));

        int jobId = await _marketplace.AcceptOfferAsync(offerId, CustomerUserId);

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();
        var snap = await conn.QuerySingleOrDefaultAsync(
            "SELECT job_id, location_label, address_text, CAST(latitude AS FLOAT) AS lat, CAST(longitude AS FLOAT) AS lng FROM JobDestinationSnapshots WHERE job_id = @JobId;",
            new { JobId = jobId });

        Assert.NotNull(snap);
        Assert.Equal("Model Town, Lahore", (string)snap!.location_label);
        Assert.Equal(31.4839, (double)snap.lat, 3);
        Assert.Equal(74.3257, (double)snap.lng, 3);

        var routing = new OsrmRoutingService(
            new HttpClient(),
            new ConfigurationBuilder().Build(),
            NullLogger<OsrmRoutingService>.Instance);

        var route = await routing.GetDirectionsAsync(
            31.5204, 74.3587, "ProviderProfileFallback",
            31.4839, 74.3257, "Model Town, Lahore", "Block C", DateTime.UtcNow);

        Assert.Equal("HaversineFallback", route.RoutingSource);
        Assert.True(route.DistanceKm > 0);
        Assert.True(route.DurationMinutes >= 3.0);
    }

    [Fact]
    public async Task AdminAnnouncements_DraftUpdatePublishAndAudit_WorkWithoutDuplicates()
    {
        int annId = await _announcements.CreateDraftAsync(AdminUserId, new SaveAnnouncementCommand(
            "Scheduled Maintenance", "Maintenance window tonight.", "Maintenance", "High", "All", null, null, null, null, null));

        Assert.True(await _announcements.UpdateDraftAsync(annId, AdminUserId, new SaveAnnouncementCommand(
            "Updated Maintenance", "Updated window details.", "Maintenance", "High", "All", null, null, null, null, null)));

        int delivered = await _announcements.PublishAsync(annId, AdminUserId);
        Assert.True(delivered >= 1);

        // Re-publishing must not duplicate deliveries
        int secondPublish = await _announcements.PublishAsync(annId, AdminUserId);
        Assert.Equal(0, secondPublish);

        Assert.True(await _announcements.SetStatusAsync(annId, AdminUserId, "Deactivated"));

        var logs = await _announcements.GetAuditLogsAsync();
        Assert.Contains(logs.Items, l => l.EntityId == annId && l.ActionType == "AnnouncementPublished");
    }

    private async Task SeedAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();
        _providerServiceId = await conn.ExecuteScalarAsync<int>("""
            SET IDENTITY_INSERT AspNetUsers ON;
            INSERT INTO AspNetUsers (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                                     PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed,
                                     TwoFactorEnabled, LockoutEnabled, AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
            VALUES
                (@AId, 'laadmin889', 'LAADMIN889', 'laadmin889@test.availync', 'LAADMIN889@TEST.AVAILYNC', 1, 'h', 's1', 'c1', 0, 0, 0, 0, 'LA Admin', 1, SYSUTCDATETIME()),
                (@CId, 'lacust889', 'LACUST889', 'lacust889@test.availync', 'LACUST889@TEST.AVAILYNC', 1, 'h', 's2', 'c2', 0, 0, 0, 0, 'LA Customer', 1, SYSUTCDATETIME()),
                (@PId, 'laprov889', 'LAPROV889', 'laprov889@test.availync', 'LAPROV889@TEST.AVAILYNC', 1, 'h', 's3', 'c3', 0, 0, 0, 0, 'LA Provider', 1, SYSUTCDATETIME());
            SET IDENTITY_INSERT AspNetUsers OFF;

            INSERT INTO ProviderProfiles (user_id, bio, area_id, address_text, latitude, longitude, service_radius_km, claimed_experience_years, profile_status)
            VALUES (@PId, 'Test', 1, 'Lahore', 31.5204, 74.3587, 25.0, 5, 'Active');

            INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
            SELECT @PId, days.DayOfWeek, 0, 1440 FROM (VALUES (0),(1),(2),(3),(4),(5),(6)) AS days(DayOfWeek);

            INSERT INTO ProviderServices (provider_user_id, category_id, title, description, price_model, price_amount, is_active)
            VALUES (@PId, 1, 'LA Electrical', 'Wiring', 'Fixed', 2000.00, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { AId = AdminUserId, CId = CustomerUserId, PId = ProviderUserId });
    }

    private async Task CleanupAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync("""
            DELETE FROM AdminAnnouncementDeliveries WHERE recipient_user_id IN (@AId, @CId, @PId)
                OR announcement_id IN (SELECT announcement_id FROM AdminAnnouncements WHERE created_by_user_id = @AId);
            DELETE FROM AdminAnnouncements WHERE created_by_user_id = @AId;
            DELETE FROM AdminAuditLogs WHERE admin_user_id = @AId;
            DELETE FROM NotificationOutbox WHERE recipient_user_id IN (@AId, @CId, @PId);
            DELETE FROM Notifications WHERE recipient_user_id IN (@AId, @CId, @PId);
            DELETE FROM NotificationPreferences WHERE user_id IN (@AId, @CId, @PId);
            DELETE FROM ConversationReports WHERE reported_by_user_id IN (@AId, @CId, @PId)
                OR conversation_id IN (SELECT conversation_id FROM Conversations WHERE customer_user_id IN (@CId, @PId) OR provider_user_id IN (@CId, @PId));
            DELETE FROM Conversations WHERE customer_user_id IN (@CId, @PId) OR provider_user_id IN (@CId, @PId);

            ALTER TABLE JobStatusHistory DISABLE TRIGGER TR_JobStatusHistory_AppendOnly;
            DELETE FROM JobStatusHistory WHERE changed_by_user_id IN (@AId, @CId, @PId);
            DELETE FROM JobStatusHistory WHERE job_id IN (SELECT job_id FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@CId, @PId)));
            ALTER TABLE JobStatusHistory ENABLE TRIGGER TR_JobStatusHistory_AppendOnly;

            DELETE FROM JobDestinationSnapshots WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@CId, @PId));
            DELETE FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@CId, @PId));
            DELETE FROM RequestOffers WHERE parent_offer_id IS NOT NULL AND (offered_by_user_id IN (@CId, @PId) OR resolved_by_user_id IN (@CId, @PId));
            DELETE FROM RequestOffers WHERE offered_by_user_id IN (@CId, @PId) OR resolved_by_user_id IN (@CId, @PId);
            DELETE FROM ServiceRequests WHERE customer_user_id IN (@CId, @PId);

            DELETE FROM ProviderAvailabilityRules WHERE provider_user_id = @PId;
            DELETE FROM ProviderServices WHERE provider_user_id = @PId;
            DELETE FROM ProviderProfiles WHERE user_id = @PId;
            DELETE FROM AspNetUsers WHERE Id IN (@AId, @CId, @PId);
            """, new { AId = AdminUserId, CId = CustomerUserId, PId = ProviderUserId });
    }
}

// Integration-tests location lookups, destination snapshots, and admin announcements against LocalDB.
