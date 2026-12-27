using Availync.Core.Models;
using Availync.Data;
using Availync.Data.Marketplace;
using Availync.Data.Messaging;
using Availync.Data.Notifications;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.NotificationsAndMessaging;

[Collection("DatabaseIntegrationTests")]
[Trait("Category", "DatabaseIntegration")]
public class NotificationsAndMessagingIntegrationTests : IAsyncLifetime
{
    private readonly string _connectionString;
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly NotificationRepository _notifications;
    private readonly MessagingRepository _messaging;
    private readonly MarketplaceRepository _marketplace;

    private const int CustomerId = 888101;
    private const int ProviderId = 888102;
    private const int ThirdPartyId = 888103;
    private const int AdminId = 888104;
    private int _providerServiceId;

    public NotificationsAndMessagingIntegrationTests()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<NotificationsAndMessagingIntegrationTests>()
            .Build();

        _connectionString = config.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";

        _connectionFactory = new SqlConnectionFactory(_connectionString);
        _notifications = new NotificationRepository(_connectionFactory);
        _messaging = new MessagingRepository(_connectionFactory, _notifications);
        _marketplace = new MarketplaceRepository(_connectionFactory, _notifications, _messaging);
    }

    public async Task InitializeAsync()
    {
        await CleanupTestDataAsync();
        await SeedBaseTestDataAsync();
    }

    public async Task DisposeAsync()
    {
        await CleanupTestDataAsync();
    }

    [Fact]
    public async Task EndToEnd_RequestOfferMessagingNegotiationJobCompletionAndClearChat_WorksAtomically()
    {
        // 1. Customer creates a request
        int requestId = await _marketplace.CreateRequestAsync(new CreateRequestCommand(
            CustomerUserId: CustomerId,
            ProviderServiceId: _providerServiceId,
            Description: "Install backup UPS inverter",
            LocationLabel: "DHA Phase 5",
            AddressText: "House 44, DHA Phase 5, Lahore",
            Latitude: 31.4697,
            Longitude: 74.4071,
            LocationSource: "GPS",
            ScheduledStartUtc: DateTime.UtcNow.AddDays(3),
            ScheduledEndUtc: DateTime.UtcNow.AddDays(3).AddHours(2),
            BudgetMin: 3000m,
            BudgetMax: 6000m));

        var custNotifs = await _notifications.GetNotificationsAsync(CustomerId);
        Assert.Contains(custNotifs.Items, n => n.EventType == NotificationEventTypes.RequestCreated && n.RelatedEntityId == requestId);

        var provNotifs = await _notifications.GetNotificationsAsync(ProviderId);
        Assert.Contains(provNotifs.Items, n => n.EventType == NotificationEventTypes.NewRequestOpportunity && n.RelatedEntityId == requestId);

        var adminNotifs = await _notifications.GetNotificationsAsync(AdminId);
        Assert.Contains(adminNotifs.Items, n => n.EventType == NotificationEventTypes.RequestCreatedAdmin && n.RelatedEntityId == requestId);

        // 2. Provider submits an offer -> creates single unique conversation
        var startUtc = DateTime.UtcNow.Date.AddDays(4).AddHours(10);
        var endUtc = startUtc.AddHours(2);
        int offerId1 = await _marketplace.CreateOfferAsync(new CreateOfferCommand(
            RequestId: requestId,
            OfferedByUserId: ProviderId,
            PriceAmount: 4500m,
            ProposedStartUtc: startUtc,
            ProposedEndUtc: endUtc,
            ScopeDescription: "Full installation and testing"));

        Assert.True(offerId1 > 0);

        var custConvs = await _messaging.GetConversationsAsync(CustomerId);
        var conv = Assert.Single(custConvs.Items, c => c.RequestId == requestId);
        Assert.Equal("Active", conv.Status);
        Assert.Null(conv.JobId);

        // 3. Customer sends a normal message -> Provider receives it + NewMessage notification (without private text!)
        string secretText = "Gate code is 9944, please arrive at 10am";
        var msg1Result = await _messaging.SendMessageAsync(conv.ConversationId, CustomerId, secretText);
        Assert.Equal(ProviderId, msg1Result.RecipientUserId);

        var provMsgs = await _messaging.GetMessagesAsync(conv.ConversationId, ProviderId);
        Assert.Single(provMsgs.Items);
        Assert.Equal(secretText, provMsgs.Items[0].MessageContent);

        var provNotifsAfterMsg = await _notifications.GetNotificationsAsync(ProviderId, eventType: NotificationEventTypes.NewMessage);
        Assert.Single(provNotifsAfterMsg.Items);
        Assert.DoesNotContain("9944", provNotifsAfterMsg.Items[0].Title);
        Assert.DoesNotContain("9944", provNotifsAfterMsg.Items[0].Description);

        // Customer must NOT receive duplicate NewMessage notification for own message
        var custMsgNotifs = await _notifications.GetNotificationsAsync(CustomerId, eventType: NotificationEventTypes.NewMessage);
        Assert.Empty(custMsgNotifs.Items);

        // Admin must NOT receive ordinary private messages
        var adminMsgNotifs = await _notifications.GetNotificationsAsync(AdminId, eventType: NotificationEventTypes.NewMessage);
        Assert.Empty(adminMsgNotifs.Items);

        // 4. Provider replies and marks read
        await _messaging.MarkConversationReadAsync(conv.ConversationId, ProviderId);
        await _messaging.SendMessageAsync(conv.ConversationId, ProviderId, "Got it, I will be there at 10am.");
        Assert.Equal(1, await _messaging.GetTotalUnreadMessageCountAsync(CustomerId));

        // 5. Customer submits counteroffer through existing negotiation endpoint (separate from chat!)
        int counterOfferId = await _marketplace.CounterOfferAsync(new CounterOfferCommand(
            ParentOfferId: offerId1,
            OfferedByUserId: CustomerId,
            PriceAmount: 4000m,
            ProposedStartUtc: startUtc,
            ProposedEndUtc: endUtc,
            ScopeDescription: "Installation with my own cable"));
        Assert.True(counterOfferId > 0);

        // Still only 1 conversation for this request+customer+provider pair (no duplicates!)
        var custConvsAfterCounter = await _messaging.GetConversationsAsync(CustomerId);
        Assert.Single(custConvsAfterCounter.Items, c => c.RequestId == requestId);

        var provCounterNotifs = await _notifications.GetNotificationsAsync(ProviderId, eventType: NotificationEventTypes.CounterOfferReceived);
        Assert.Single(provCounterNotifs.Items);

        // 6. Provider accepts counteroffer -> creates Job and links Conversation.job_id
        int jobId = await _marketplace.AcceptOfferAsync(counterOfferId, ProviderId);
        Assert.True(jobId > 0);

        var linkedConv = await _messaging.GetConversationByIdAsync(conv.ConversationId, CustomerId);
        Assert.NotNull(linkedConv);
        Assert.Equal(jobId, linkedConv!.JobId);

        // 7. Provider starts job -> chat must NOT be cleared yet!
        await _marketplace.StartJobAsync(jobId, ProviderId);
        var msgsDuringJob = await _messaging.GetMessagesAsync(conv.ConversationId, CustomerId);
        Assert.Equal(2, msgsDuringJob.Items.Count);

        // 8. Security & IDOR checks before completion
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _messaging.GetConversationByIdAsync(conv.ConversationId, ThirdPartyId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _messaging.GetMessagesAsync(conv.ConversationId, ThirdPartyId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _messaging.SendMessageAsync(conv.ConversationId, ThirdPartyId, "Hijack"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _messaging.MarkConversationReadAsync(conv.ConversationId, ThirdPartyId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _messaging.ReportConversationAsync(conv.ConversationId, ThirdPartyId, "Fake report"));

        // Validation checks
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _messaging.SendMessageAsync(conv.ConversationId, CustomerId, "   "));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _messaging.SendMessageAsync(conv.ConversationId, CustomerId, new string('x', 2001)));

        // SQL injection string is parameterized safely
        await _messaging.SendMessageAsync(conv.ConversationId, CustomerId, "'; DROP TABLE Messages; --");

        // 9. Provider completes job -> atomically clears chat & deletes all Messages!
        await _marketplace.CompleteJobAsync(jobId, ProviderId);

        // Verify physical deletion in SQL Server
        await using (var conn = new SqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            int remainingRows = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM Messages WHERE conversation_id = @ConvId;",
                new { ConvId = conv.ConversationId });
            Assert.Equal(0, remainingRows);

            int pendingMsgOutbox = await conn.ExecuteScalarAsync<int>(@"
                SELECT COUNT(*) FROM NotificationOutbox o
                INNER JOIN Notifications n ON n.notification_id = o.notification_id
                WHERE n.related_entity_type = 'Conversation'
                  AND n.related_entity_id = @ConvId
                  AND n.event_type = 'NewMessage'
                  AND o.status IN ('Pending', 'Processing');",
                new { ConvId = conv.ConversationId });
            Assert.Equal(0, pendingMsgOutbox);
        }

        // Disappears from active conversation list
        var activeAfterComplete = await _messaging.GetConversationsAsync(CustomerId);
        Assert.DoesNotContain(activeAfterComplete.Items, c => c.ConversationId == conv.ConversationId);

        // Both participants cannot retrieve message history or send new messages
        await Assert.ThrowsAsync<ConversationClearedException>(() =>
            _messaging.GetMessagesAsync(conv.ConversationId, CustomerId));
        await Assert.ThrowsAsync<ConversationClearedException>(() =>
            _messaging.GetMessagesAsync(conv.ConversationId, ProviderId));
        await Assert.ThrowsAsync<ConversationClearedException>(() =>
            _messaging.SendMessageAsync(conv.ConversationId, CustomerId, "Late message"));
        await Assert.ThrowsAsync<ConversationClearedException>(() =>
            _messaging.SendMessageAsync(conv.ConversationId, ProviderId, "Late reply"));

        // Idempotency: running clear again in a transaction must not fail
        await using (var conn = new SqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            await using var trans = (SqlTransaction)await conn.BeginTransactionAsync();
            var secondClear = await _messaging.ClearConversationForCompletedJobInTransactionAsync(conn, trans, jobId, requestId);
            await trans.CommitAsync();
            Assert.NotNull(secondClear);
        }
    }

    [Fact]
    public async Task NotificationOwnership_Deduplication_OutboxRetryAndPreferences_WorkAsExpected()
    {
        // Deduplication check
        int? id1 = await _notifications.CreateAsync(new CreateNotificationCommand(
            CustomerId, NotificationEventTypes.RequestUpdated, "Title", "Desc", "ServiceRequest", 1, "dedupe-key-1"));
        int? id2 = await _notifications.CreateAsync(new CreateNotificationCommand(
            CustomerId, NotificationEventTypes.RequestUpdated, "Title", "Desc", "ServiceRequest", 1, "dedupe-key-1"));
        Assert.NotNull(id1);
        Assert.Equal(id1, id2);

        // Ownership / IDOR check: ThirdPartyId cannot mark CustomerId's notification as read or delete it
        Assert.False(await _notifications.MarkAsReadAsync(id1!.Value, ThirdPartyId));
        Assert.False(await _notifications.DeleteAsync(id1.Value, ThirdPartyId));
        Assert.Equal(1, await _notifications.GetUnreadCountAsync(CustomerId));

        // Outbox claim + retry + failure tracking
        OutboxDispatchItem? item = null;
        for (int attempt = 0; attempt < 40 && item is null; attempt++)
        {
            var batch = await _notifications.ClaimPendingOutboxBatchAsync(200);
            item = batch.SingleOrDefault(b => b.NotificationId == id1.Value);
            if (batch.Count == 0) break;
        }
        Assert.NotNull(item);

        await _notifications.MarkOutboxRetryOrFailedAsync(item.OutboxId, currentRetryCount: 0, maxRetries: 2, "Transient Hub failure");
        await _notifications.MarkOutboxDeliveredAsync(item.OutboxId); // no-op when not Processing

        // Preferences: disabling offer updates blocks non-essential offer notifications,
        // but essential security notifications (AccountSuspended) are NEVER blocked!
        await _notifications.UpdatePreferencesAsync(CustomerId, new UpdateNotificationPreferencesCommand(
            InAppEnabled: true,
            RequestUpdatesEnabled: true,
            OfferUpdatesEnabled: false,
            JobUpdatesEnabled: true,
            MessageAlertsEnabled: true,
            ReviewAlertsEnabled: true));

        int? blockedOffer = await _notifications.CreateAsync(new CreateNotificationCommand(
            CustomerId, NotificationEventTypes.OfferReceived, "Offer", "Blocked by preference"));
        Assert.Null(blockedOffer);

        int? essentialSecurity = await _notifications.CreateAsync(new CreateNotificationCommand(
            CustomerId, NotificationEventTypes.AccountSuspended, "Suspended", "Essential alert", IsEssential: true));
        Assert.NotNull(essentialSecurity);

        // Owner marks all as read
        int marked = await _notifications.MarkAllAsReadAsync(CustomerId);
        Assert.True(marked >= 2);
        Assert.Equal(0, await _notifications.GetUnreadCountAsync(CustomerId));
    }

    [Fact]
    public async Task AdminAnnouncementNotifications_CanBeDeletedIndividuallyAndViaClearAll()
    {
        int? n1 = await _notifications.CreateAsync(new CreateNotificationCommand(
            CustomerId, "Announcement:System", "[High] Maintenance", "Planned downtime.", IsEssential: true));
        int? n2 = await _notifications.CreateAsync(new CreateNotificationCommand(
            CustomerId, "Announcement:General", "[Normal] Welcome", "Welcome to Availync.", IsEssential: false));
        Assert.NotNull(n1);
        Assert.NotNull(n2);

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();
        int annId = await conn.ExecuteScalarAsync<int>("""
            INSERT INTO AdminAnnouncements (created_by_user_id, title, message, category, priority, target_audience, status, published_at_utc)
            VALUES (@AdminId, 'Test Ann', 'Test Msg', 'System', 'High', 'All', 'Published', SYSUTCDATETIME());
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { AdminId });
        int annId2 = await conn.ExecuteScalarAsync<int>("""
            INSERT INTO AdminAnnouncements (created_by_user_id, title, message, category, priority, target_audience, status, published_at_utc)
            VALUES (@AdminId, 'Test Ann 2', 'Test Msg 2', 'General', 'Normal', 'All', 'Published', SYSUTCDATETIME());
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { AdminId });

        await conn.ExecuteAsync("""
            INSERT INTO AdminAnnouncementDeliveries (announcement_id, recipient_user_id, notification_id)
            VALUES (@Ann1, @CustId, @N1), (@Ann2, @CustId, @N2);
            """, new { Ann1 = annId, Ann2 = annId2, CustId = CustomerId, N1 = n1.Value, N2 = n2.Value });

        // Individual delete of an Admin-announcement-linked notification must succeed without FK failure
        Assert.True(await _notifications.DeleteAsync(n1.Value, CustomerId));

        // Delivery record must be preserved with notification_id = NULL
        int? remainingLink1 = await conn.ExecuteScalarAsync<int?>(
            "SELECT notification_id FROM AdminAnnouncementDeliveries WHERE announcement_id = @AnnId AND recipient_user_id = @CustId;",
            new { AnnId = annId, CustId = CustomerId });
        Assert.Null(remainingLink1);

        // Role-scoped Clear All must also succeed for Admin-announcement-linked notifications
        int cleared = await _notifications.DeleteAllAsync(CustomerId, role: "customer");
        Assert.True(cleared >= 1);

        int? remainingLink2 = await conn.ExecuteScalarAsync<int?>(
            "SELECT notification_id FROM AdminAnnouncementDeliveries WHERE announcement_id = @Ann2 AND recipient_user_id = @CustId;",
            new { Ann2 = annId2, CustId = CustomerId });
        Assert.Null(remainingLink2);
    }

    private async Task SeedBaseTestDataAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        const string sql = @"
            SET IDENTITY_INSERT AspNetUsers ON;
            INSERT INTO AspNetUsers (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                                     PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed,
                                     TwoFactorEnabled, LockoutEnabled, AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
            VALUES
                (@CId, 'nmcust888101', 'NMCUST888101', 'nmcust888101@test.availync', 'NMCUST888101@TEST.AVAILYNC', 1,
                 'hash', 's1', 'c1', 0, 0, 0, 0, 'NM Customer', 1, SYSUTCDATETIME()),
                (@PId, 'nmprov888102', 'NMPROV888102', 'nmprov888102@test.availync', 'NMPROV888102@TEST.AVAILYNC', 1,
                 'hash', 's2', 'c2', 0, 0, 0, 0, 'NM Provider', 1, SYSUTCDATETIME()),
                (@TId, 'nmthird888103', 'NMTHIRD888103', 'nmthird888103@test.availync', 'NMTHIRD888103@TEST.AVAILYNC', 1,
                 'hash', 's3', 'c3', 0, 0, 0, 0, 'NM ThirdParty', 1, SYSUTCDATETIME()),
                (@AId, 'nmadmin888104', 'NMADMIN888104', 'nmadmin888104@test.availync', 'NMADMIN888104@TEST.AVAILYNC', 1,
                 'hash', 's4', 'c4', 0, 0, 0, 0, 'NM Admin', 1, SYSUTCDATETIME());
            SET IDENTITY_INSERT AspNetUsers OFF;

            IF NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName = 'ADMIN')
            BEGIN
                INSERT INTO AspNetRoles (Name, NormalizedName, ConcurrencyStamp) VALUES ('Admin', 'ADMIN', NEWID());
            END
            INSERT INTO AspNetUserRoles (UserId, RoleId)
            SELECT @AId, Id FROM AspNetRoles WHERE NormalizedName = 'ADMIN';

            INSERT INTO ProviderProfiles (user_id, bio, area_id, address_text, latitude, longitude, service_radius_km, claimed_experience_years, profile_status)
            VALUES (@PId, 'Test provider', 1, 'DHA', 31.4697, 74.4071, 20.0, 5, 'Active');

            INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
            SELECT @PId, days.DayOfWeek, 0, 1440
            FROM (VALUES (0),(1),(2),(3),(4),(5),(6)) AS days(DayOfWeek);

            INSERT INTO ProviderServices (provider_user_id, category_id, title, description, price_model, price_amount, is_active)
            VALUES (@PId, 1, 'Electrical Pro', 'UPS and wiring', 'Fixed', 3000.00, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);";

        _providerServiceId = await conn.ExecuteScalarAsync<int>(sql, new
        {
            CId = CustomerId,
            PId = ProviderId,
            TId = ThirdPartyId,
            AId = AdminId
        });
    }

    private async Task CleanupTestDataAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        const string sql = @"
            DELETE FROM AdminAnnouncementDeliveries WHERE recipient_user_id IN (@CId, @PId, @TId, @AId)
                OR announcement_id IN (SELECT announcement_id FROM AdminAnnouncements WHERE created_by_user_id = @AId);
            DELETE FROM AdminAnnouncements WHERE created_by_user_id = @AId;
            DELETE FROM NotificationOutbox WHERE recipient_user_id IN (@CId, @PId, @TId, @AId);
            DELETE FROM Notifications WHERE recipient_user_id IN (@CId, @PId, @TId, @AId);
            DELETE FROM NotificationPreferences WHERE user_id IN (@CId, @PId, @TId, @AId);
            DELETE FROM ConversationReports WHERE reported_by_user_id IN (@CId, @PId, @TId, @AId)
                OR conversation_id IN (SELECT conversation_id FROM Conversations WHERE customer_user_id IN (@CId, @PId, @TId, @AId) OR provider_user_id IN (@CId, @PId, @TId, @AId));
            DELETE FROM Conversations WHERE customer_user_id IN (@CId, @PId, @TId, @AId) OR provider_user_id IN (@CId, @PId, @TId, @AId);

            ALTER TABLE JobStatusHistory DISABLE TRIGGER TR_JobStatusHistory_AppendOnly;
            DELETE FROM JobStatusHistory WHERE changed_by_user_id IN (@CId, @PId, @TId, @AId);
            DELETE FROM JobStatusHistory WHERE job_id IN (SELECT job_id FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@CId, @PId, @TId, @AId)));
            ALTER TABLE JobStatusHistory ENABLE TRIGGER TR_JobStatusHistory_AppendOnly;

            DELETE FROM JobDestinationSnapshots WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@CId, @PId, @TId, @AId));
            DELETE FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@CId, @PId, @TId, @AId));
            DELETE FROM RequestOffers WHERE parent_offer_id IS NOT NULL AND (offered_by_user_id IN (@CId, @PId, @TId, @AId) OR resolved_by_user_id IN (@CId, @PId, @TId, @AId));
            DELETE FROM RequestOffers WHERE offered_by_user_id IN (@CId, @PId, @TId, @AId) OR resolved_by_user_id IN (@CId, @PId, @TId, @AId);
            DELETE FROM ServiceRequests WHERE customer_user_id IN (@CId, @PId, @TId, @AId);

            DELETE FROM ProviderAvailabilityRules WHERE provider_user_id IN (@CId, @PId, @TId, @AId);
            DELETE FROM ProviderServices WHERE provider_user_id IN (@CId, @PId, @TId, @AId);
            DELETE FROM ProviderProfiles WHERE user_id IN (@CId, @PId, @TId, @AId);
            DELETE FROM AspNetUserRoles WHERE UserId IN (@CId, @PId, @TId, @AId);
            DELETE FROM AspNetUsers WHERE Id IN (@CId, @PId, @TId, @AId);";

        await conn.ExecuteAsync(sql, new
        {
            CId = CustomerId,
            PId = ProviderId,
            TId = ThirdPartyId,
            AId = AdminId
        });
    }
}

// Integration-tests notifications, conversations, messages, and outbox rows in SQL Server LocalDB.
