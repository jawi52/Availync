using Availync.Api.Auth;
using Availync.Api.Controllers;
using Availync.Api.Hubs;
using Availync.Api.Services;
using Availync.Data;
using Availync.Data.Marketplace;
using Availync.Data.Messaging;
using Availync.Data.Notifications;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.NotificationsAndMessaging;

[Collection("DatabaseIntegrationTests")]
[Trait("Category", "DatabaseIntegration")]
public sealed class RoleSeparationIntegrationTests : IAsyncLifetime
{
    private readonly string _connectionString;
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly NotificationRepository _notifications;
    private readonly MessagingRepository _messaging;
    private readonly MarketplaceRepository _marketplace;

    private const int UserEDualRole = 779101;
    private const int UserFCustomer = 779102;
    private const int UserGProvider = 779103;
    private static readonly int[] AllIds = [UserEDualRole, UserFCustomer, UserGProvider];

    private int _serviceE;
    private int _serviceG;

    public RoleSeparationIntegrationTests()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<RoleSeparationIntegrationTests>()
            .AddEnvironmentVariables()
            .Build();

        _connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? config.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";

        _connectionFactory = new SqlConnectionFactory(_connectionString);
        _notifications = new NotificationRepository(_connectionFactory);
        _messaging = new MessagingRepository(_connectionFactory, _notifications);
        _marketplace = new MarketplaceRepository(_connectionFactory, _notifications, _messaging);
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
    public async Task DualRole_NotificationsAndConversations_AreStrictlySeparatedByRole()
    {
        // 1. User F (customer) submits a request to User E (as PROVIDER)
        int reqAsProvider = await _marketplace.CreateRequestAsync(new CreateRequestCommand(
            CustomerUserId: UserFCustomer,
            ProviderServiceId: _serviceE,
            Description: "Need User E as provider",
            LocationLabel: "Gulberg",
            AddressText: null,
            Latitude: 31.5204,
            Longitude: 74.3587,
            LocationSource: "GPS",
            ScheduledStartUtc: DateTime.UtcNow.AddDays(2),
            ScheduledEndUtc: DateTime.UtcNow.AddDays(2).AddHours(2),
            BudgetMin: 1000m,
            BudgetMax: 5000m));

        // 2. User E (as CUSTOMER) submits a request to User G (provider)
        int reqAsCustomer = await _marketplace.CreateRequestAsync(new CreateRequestCommand(
            CustomerUserId: UserEDualRole,
            ProviderServiceId: _serviceG,
            Description: "Need User G as provider",
            LocationLabel: "DHA",
            AddressText: null,
            Latitude: 31.4700,
            Longitude: 74.4000,
            LocationSource: "GPS",
            ScheduledStartUtc: DateTime.UtcNow.AddDays(3),
            ScheduledEndUtc: DateTime.UtcNow.AddDays(3).AddHours(2),
            BudgetMin: 1000m,
            BudgetMax: 4000m));

        // 3. Provider G sends offer to Customer E
        await _marketplace.CreateOfferAsync(new CreateOfferCommand(
            reqAsCustomer, UserGProvider, 2500m, DateTime.UtcNow.AddDays(3), DateTime.UtcNow.AddDays(3).AddHours(2), "Offer from G"));

        // 4. Provider E sends offer to Customer F
        await _marketplace.CreateOfferAsync(new CreateOfferCommand(
            reqAsProvider, UserEDualRole, 6000m, DateTime.UtcNow.AddDays(2), DateTime.UtcNow.AddDays(2).AddHours(2), "Offer from E"));

        // 5. Add a ReviewReceived (provider-only) and AccountReactivated (account-wide) notification for E
        await _notifications.CreateAsync(new CreateNotificationCommand(
            UserEDualRole, NotificationEventTypes.ReviewReceived, "New 5-star review", "Customer left a review", "Review", 999001));
        await _notifications.CreateAsync(new CreateNotificationCommand(
            UserEDualRole, NotificationEventTypes.AccountReactivated, "Account reactivated", "Welcome back", "User", UserEDualRole, IsEssential: true));
        // Add an admin-only notification that must NEVER leak into customer or provider mode
        await _notifications.CreateAsync(new CreateNotificationCommand(
            UserEDualRole, NotificationEventTypes.RequestCreatedAdmin, "Admin alert", "Platform request", "ServiceRequest", reqAsProvider,
            DedupeKey: $"req-created:{reqAsProvider}:admin:{UserEDualRole}"));

        // 6. Verify Notification role separation for dual-role User E
        var custNotifs = await _notifications.GetNotificationsAsync(UserEDualRole, role: "customer", pageSize: 50);
        var provNotifs = await _notifications.GetNotificationsAsync(UserEDualRole, role: "provider", pageSize: 50);

        Assert.Contains(custNotifs.Items, n => n.EventType == NotificationEventTypes.RequestCreated && n.RelatedEntityId == reqAsCustomer);
        Assert.Contains(custNotifs.Items, n => n.EventType == NotificationEventTypes.OfferReceived && n.RelatedEntityId == reqAsCustomer);
        Assert.Contains(custNotifs.Items, n => n.EventType == NotificationEventTypes.AccountReactivated);
        Assert.DoesNotContain(custNotifs.Items, n => n.EventType == NotificationEventTypes.NewRequestOpportunity);
        Assert.DoesNotContain(custNotifs.Items, n => n.EventType == NotificationEventTypes.OfferSubmitted);
        Assert.DoesNotContain(custNotifs.Items, n => n.EventType == NotificationEventTypes.ReviewReceived);
        Assert.DoesNotContain(custNotifs.Items, n => n.EventType == NotificationEventTypes.RequestCreatedAdmin);
        Assert.All(custNotifs.Items, n => Assert.True(n.Audience is "customer" or "account"));

        Assert.Contains(provNotifs.Items, n => n.EventType == NotificationEventTypes.NewRequestOpportunity && n.RelatedEntityId == reqAsProvider);
        Assert.Contains(provNotifs.Items, n => n.EventType == NotificationEventTypes.OfferSubmitted && n.RelatedEntityId == reqAsProvider);
        Assert.Contains(provNotifs.Items, n => n.EventType == NotificationEventTypes.ReviewReceived);
        Assert.Contains(provNotifs.Items, n => n.EventType == NotificationEventTypes.AccountReactivated);
        Assert.DoesNotContain(provNotifs.Items, n => n.EventType == NotificationEventTypes.RequestCreated);
        Assert.DoesNotContain(provNotifs.Items, n => n.EventType == NotificationEventTypes.OfferReceived);
        Assert.DoesNotContain(provNotifs.Items, n => n.EventType == NotificationEventTypes.RequestCreatedAdmin);
        Assert.All(provNotifs.Items, n => Assert.True(n.Audience is "provider" or "account"));

        // 7. Verify Conversation & Message unread-count role separation for dual-role User E
        int convAsProvider = (await _messaging.GetConversationsAsync(UserEDualRole, role: "provider")).Items
            .Single(c => c.RequestId == reqAsProvider).ConversationId;
        int convAsCustomer = (await _messaging.GetConversationsAsync(UserEDualRole, role: "customer")).Items
            .Single(c => c.RequestId == reqAsCustomer).ConversationId;

        await _messaging.SendMessageAsync(convAsProvider, UserFCustomer, "Hi Provider E");
        await _messaging.SendMessageAsync(convAsCustomer, UserGProvider, "Hi Customer E");

        var custConvs = await _messaging.GetConversationsAsync(UserEDualRole, role: "customer");
        var provConvs = await _messaging.GetConversationsAsync(UserEDualRole, role: "provider");

        Assert.Single(custConvs.Items);
        Assert.Equal(UserEDualRole, custConvs.Items[0].CustomerUserId);
        Assert.Equal(convAsCustomer, custConvs.Items[0].ConversationId);

        Assert.Single(provConvs.Items);
        Assert.Equal(UserEDualRole, provConvs.Items[0].ProviderUserId);
        Assert.Equal(convAsProvider, provConvs.Items[0].ConversationId);

        Assert.Equal(1, await _messaging.GetTotalUnreadMessageCountAsync(UserEDualRole, role: "customer"));
        Assert.Equal(1, await _messaging.GetTotalUnreadMessageCountAsync(UserEDualRole, role: "provider"));
        Assert.Equal(2, await _messaging.GetTotalUnreadMessageCountAsync(UserEDualRole));

        // 8. Mark-all-read in CUSTOMER mode MUST NOT mark PROVIDER notifications read
        int custUnreadBefore = await _notifications.GetUnreadCountAsync(UserEDualRole, role: "customer");
        int provUnreadBefore = await _notifications.GetUnreadCountAsync(UserEDualRole, role: "provider");
        Assert.True(custUnreadBefore >= 3);
        Assert.True(provUnreadBefore >= 4);

        await _notifications.MarkAllAsReadAsync(UserEDualRole, role: "customer");
        Assert.Equal(0, await _notifications.GetUnreadCountAsync(UserEDualRole, role: "customer"));
        Assert.True(await _notifications.GetUnreadCountAsync(UserEDualRole, role: "provider") >= 3);

        // 9. Clear-all in CUSTOMER mode MUST leave PROVIDER notifications intact
        await _notifications.DeleteAllAsync(UserEDualRole, role: "customer");
        Assert.Equal(0, (await _notifications.GetNotificationsAsync(UserEDualRole, role: "customer")).TotalCount);
        var provAfterCustClear = await _notifications.GetNotificationsAsync(UserEDualRole, role: "provider");
        Assert.Contains(provAfterCustClear.Items, n => n.EventType == NotificationEventTypes.NewRequestOpportunity);
        Assert.Contains(provAfterCustClear.Items, n => n.EventType == NotificationEventTypes.ReviewReceived);

        // 10. Controllers reject invalid role values with 400
        var notifCtrl = new NotificationsController(_notifications, new StubUser(UserEDualRole));
        Assert.IsType<BadRequestObjectResult>(await notifCtrl.GetNotifications(role: "superadmin"));
        Assert.IsType<BadRequestObjectResult>(await notifCtrl.GetUnreadCount(role: "superadmin"));
        Assert.IsType<BadRequestObjectResult>(await notifCtrl.MarkAllAsRead(role: "superadmin"));
        Assert.IsType<BadRequestObjectResult>(await notifCtrl.ClearAll(role: "superadmin"));
    }

    private async Task SeedAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        await conn.ExecuteAsync(@"
            SET IDENTITY_INSERT AspNetUsers ON;
            INSERT INTO AspNetUsers (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                                     PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed,
                                     TwoFactorEnabled, LockoutEnabled, AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
            VALUES
                (779101, 'role_e', 'ROLE_E', 'role_e@test.availync', 'ROLE_E@TEST.AVAILYNC', 1, 'h', 's1', 'c1', 0, 0, 0, 0, 'Dual Role E', 1, SYSUTCDATETIME()),
                (779102, 'role_f', 'ROLE_F', 'role_f@test.availync', 'ROLE_F@TEST.AVAILYNC', 1, 'h', 's2', 'c2', 0, 0, 0, 0, 'Customer F', 1, SYSUTCDATETIME()),
                (779103, 'role_g', 'ROLE_G', 'role_g@test.availync', 'ROLE_G@TEST.AVAILYNC', 1, 'h', 's3', 'c3', 0, 0, 0, 0, 'Provider G', 1, SYSUTCDATETIME());
            SET IDENTITY_INSERT AspNetUsers OFF;");

        foreach (int pid in new[] { UserEDualRole, UserGProvider })
        {
            await conn.ExecuteAsync(@"
                INSERT INTO ProviderProfiles (user_id, bio, area_id, address_text, latitude, longitude, service_radius_km, claimed_experience_years, profile_status)
                VALUES (@PId, 'Role sep test provider', 1, 'Gulberg III', 31.5204, 74.3587, 15.0, 5, 'Active');

                INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
                SELECT @PId, days.DayOfWeek, 0, 1440
                FROM (VALUES (0),(1),(2),(3),(4),(5),(6)) AS days(DayOfWeek);",
                new { PId = pid });
        }

        _serviceE = await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO ProviderServices (provider_user_id, category_id, title, description, price_model, price_amount, is_active)
            VALUES (779101, 1, 'E Provider Service', 'Service E', 'Fixed', 1000.00, 1);
            SELECT CAST(SCOPE_IDENTITY() AS INT);");

        _serviceG = await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO ProviderServices (provider_user_id, category_id, title, description, price_model, price_amount, is_active)
            VALUES (779103, 1, 'G Provider Service', 'Service G', 'Fixed', 1000.00, 1);
            SELECT CAST(SCOPE_IDENTITY() AS INT);");
    }

    private async Task CleanupAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        await conn.ExecuteAsync(@"
            DELETE FROM NotificationOutbox WHERE recipient_user_id IN @Ids;
            DELETE FROM Notifications WHERE recipient_user_id IN @Ids;
            DELETE FROM NotificationPreferences WHERE user_id IN @Ids;
            DELETE FROM Messages WHERE conversation_id IN (SELECT conversation_id FROM Conversations WHERE customer_user_id IN @Ids OR provider_user_id IN @Ids);
            DELETE FROM ConversationReports WHERE reported_by_user_id IN @Ids OR conversation_id IN (SELECT conversation_id FROM Conversations WHERE customer_user_id IN @Ids OR provider_user_id IN @Ids);
            DELETE FROM Conversations WHERE customer_user_id IN @Ids OR provider_user_id IN @Ids;

            ALTER TABLE JobStatusHistory DISABLE TRIGGER TR_JobStatusHistory_AppendOnly;
            DELETE FROM JobStatusHistory WHERE changed_by_user_id IN @Ids;
            DELETE FROM JobStatusHistory WHERE job_id IN (SELECT job_id FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN @Ids));
            ALTER TABLE JobStatusHistory ENABLE TRIGGER TR_JobStatusHistory_AppendOnly;

            DELETE FROM JobDestinationSnapshots WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN @Ids);
            DELETE FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN @Ids);
            DELETE FROM RequestOffers WHERE parent_offer_id IS NOT NULL AND (offered_by_user_id IN @Ids OR resolved_by_user_id IN @Ids);
            DELETE FROM RequestOffers WHERE offered_by_user_id IN @Ids OR resolved_by_user_id IN @Ids;
            DELETE FROM ServiceRequests WHERE customer_user_id IN @Ids;

            DELETE FROM ProviderAvailabilityRules WHERE provider_user_id IN @Ids;
            DELETE FROM ProviderServices WHERE provider_user_id IN @Ids;
            DELETE FROM ProviderProfiles WHERE user_id IN @Ids;
            DELETE FROM AspNetUsers WHERE Id IN @Ids;",
            new { Ids = AllIds });
    }

    private sealed class StubUser(int userId) : ICurrentUser
    {
        public int? UserId => userId;
        public string? Email => $"user{userId}@test.availync";
        public bool IsAuthenticated => true;
        public IEnumerable<string> Roles => ["Customer", "Provider"];
        public int RequireUserId() => userId;
    }
}

// Integration-tests strict customer and provider isolation for notifications, conversations, and unread badges.
