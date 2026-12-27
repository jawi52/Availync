using Availync.Core.Models;
using Availync.Data;
using Availync.Data.Marketplace;
using Availync.Data.Marketplace.StateMachines;
using Availync.Data.Notifications;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.Marketplace;

[Collection("DatabaseIntegrationTests")]
[Trait("Category", "DatabaseIntegration")]
public sealed class InspectionWorkflowIntegrationTests : IAsyncLifetime
{
    private readonly string _connectionString;
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly MarketplaceRepository _repo;
    private readonly NotificationRepository _notifRepo;

    private const int UserCustomer = 779101;
    private const int UserProvider = 779102;
    private const int UserOutsider = 779103;
    private const int UserDualRole = 779104;
    private const int UserOtherProv = 779105;

    private static readonly int[] AllTestUsers =
    [
        UserCustomer,
        UserProvider,
        UserOutsider,
        UserDualRole,
        UserOtherProv
    ];

    private int _serviceProvider;
    private int _serviceDual;
    private int _serviceOther;

    public InspectionWorkflowIntegrationTests()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<InspectionWorkflowIntegrationTests>()
            .AddEnvironmentVariables()
            .Build();

        _connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? config.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";

        _connectionFactory = new SqlConnectionFactory(_connectionString);
        _notifRepo = new NotificationRepository(_connectionFactory);
        _repo = new MarketplaceRepository(_connectionFactory, notifications: _notifRepo);
    }

    public async Task InitializeAsync()
    {
        await CleanupTestDataAsync();
        await SeedUsersAndServicesAsync();
    }

    public async Task DisposeAsync()
    {
        await CleanupTestDataAsync();
    }

    [Fact]
    public async Task FullCreditedLifecycle_ComputesZeroDoubleCountedTotalsAndPreservesHistory()
    {
        int reqId = await CreateRequestAsync(UserCustomer, _serviceProvider, "AC compressor noise");
        var inspStart = DateTime.UtcNow.AddDays(2);
        var inspEnd = inspStart.AddHours(1);

        int inspId = await _repo.CreateInspectionAsync(new CreateInspectionCommand(
            reqId, UserProvider, 1000m, inspStart, inspEnd, "On-site diagnostic visit"));

        // Direct offer blocked while inspection is active
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            _repo.CreateOfferAsync(new CreateOfferCommand(
                reqId, UserProvider, 5000m, inspStart.AddDays(1), inspEnd.AddDays(1), "Direct offer blocked")));

        // Duplicate active inspection blocked
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            _repo.CreateInspectionAsync(new CreateInspectionCommand(
                reqId, UserProvider, 1200m, inspStart.AddDays(1), inspEnd.AddDays(1), "Duplicate inspection")));

        await _repo.AcceptInspectionAsync(inspId, UserCustomer);
        await _repo.StartInspectionAsync(inspId, UserProvider);

        // Pre-completion final offer blocked
        await Assert.ThrowsAsync<IllegalTransitionException>(() =>
            _repo.CreateFinalOfferFromInspectionAsync(new CreateFinalOfferFromInspectionCommand(
                inspId, UserProvider, 5000m, true, inspStart.AddDays(1), inspStart.AddDays(1).AddHours(2), "Too early")));

        // InProgress inspection cannot be cancelled by either party
        await Assert.ThrowsAsync<IllegalTransitionException>(() =>
            _repo.CancelInspectionAsync(inspId, UserCustomer, "Try cancel"));
        await Assert.ThrowsAsync<IllegalTransitionException>(() =>
            _repo.CancelInspectionAsync(inspId, UserProvider, "Try cancel"));

        await _repo.CompleteInspectionAsync(inspId, UserProvider);

        // Direct offer still blocked after completed inspection
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _repo.CreateOfferAsync(new CreateOfferCommand(
                reqId, UserProvider, 5000m, inspStart.AddDays(1), inspEnd.AddDays(1), "Direct after complete")));

        // Credited final offer must exceed fee paid
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _repo.CreateFinalOfferFromInspectionAsync(new CreateFinalOfferFromInspectionCommand(
                inspId, UserProvider, 1000m, true, inspStart.AddDays(1), inspStart.AddDays(1).AddHours(2), "Equal to fee")));

        int finalOfferId = await _repo.CreateFinalOfferFromInspectionAsync(new CreateFinalOfferFromInspectionCommand(
            inspId, UserProvider, 5000m, true, inspStart.AddDays(1), inspStart.AddDays(1).AddHours(2), "Full compressor repair"));

        // Duplicate live final offer blocked
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            _repo.CreateFinalOfferFromInspectionAsync(new CreateFinalOfferFromInspectionCommand(
                inspId, UserProvider, 5200m, true, inspStart.AddDays(2), inspStart.AddDays(2).AddHours(2), "Duplicate final")));

        // Verify credit math on RequestDetailDto
        var detail = await _repo.GetRequestDetailsAsync(reqId, UserCustomer);
        Assert.NotNull(detail);
        var offer = Assert.Single(detail!.Offers);
        Assert.Equal(inspId, offer.SourceInspectionId);
        Assert.True(offer.CreditInspectionFee);
        Assert.Equal(1000m, offer.InspectionCreditAmount);
        Assert.Equal(4000m, offer.PriceAmount);
        Assert.Equal(5000m, offer.OriginalServicePrice);
        Assert.Single(detail.Inspections!);
        Assert.Equal(4, detail.Inspections![0].History.Count); // Pending, Accepted, InProgress, Completed

        // Accept and complete linked final job
        int jobId = await _repo.AcceptOfferAsync(finalOfferId, UserCustomer);
        await _repo.StartJobAsync(jobId, UserProvider);

        // A1: Customer CANNOT cancel regular job once InProgress
        await Assert.ThrowsAsync<IllegalTransitionException>(() =>
            _repo.CancelJobAsync(jobId, UserCustomer, "Customer tries to cancel active job"));

        await _repo.CompleteJobAsync(jobId, UserProvider);

        var custStats = await _repo.GetCustomerDashboardAsync(UserCustomer);
        var provStats = await _repo.GetProviderDashboardAsync(UserProvider);

        // 1,000 (Inspection) + 4,000 (net Job) = 5,000 (Original service price) — zero double counting
        Assert.Equal(1000m, custStats.CompletedInspectionSpendPkr);
        Assert.Equal(4000m, custStats.CompletedJobSpendPkr);
        Assert.Equal(5000m, custStats.TotalSpentPkr);
        Assert.Equal(1, custStats.CompletedInspections);
        Assert.Equal(1, custStats.CompletedJobs);

        Assert.Equal(1000m, provStats.CompletedInspectionValuePkr);
        Assert.Equal(4000m, provStats.CompletedJobValuePkr);
        Assert.Equal(5000m, provStats.TotalEarningsPkr);
        Assert.Equal(1, provStats.CompletedInspections);
        Assert.Equal(1, provStats.CompletedJobs);
    }

    [Fact]
    public async Task UncreditedLifecycle_TotalsAddInspectionFeeAndFullJobPrice()
    {
        int reqId = await CreateRequestAsync(UserCustomer, _serviceProvider, "Full house wiring check");
        var start = DateTime.UtcNow.AddDays(3);

        int inspId = await _repo.CreateInspectionAsync(new CreateInspectionCommand(
            reqId, UserProvider, 1500m, start, start.AddHours(1), "Inspect breaker panel"));
        await _repo.AcceptInspectionAsync(inspId, UserCustomer);
        await _repo.StartInspectionAsync(inspId, UserProvider);
        await _repo.CompleteInspectionAsync(inspId, UserProvider);

        int offerId = await _repo.CreateFinalOfferFromInspectionAsync(new CreateFinalOfferFromInspectionCommand(
            inspId, UserProvider, 6000m, false, start.AddDays(1), start.AddDays(1).AddHours(2), "Rewire panel"));

        int jobId = await _repo.AcceptOfferAsync(offerId, UserCustomer);
        await _repo.StartJobAsync(jobId, UserProvider);
        await _repo.CompleteJobAsync(jobId, UserProvider);

        var custStats = await _repo.GetCustomerDashboardAsync(UserCustomer);
        Assert.Equal(1500m, custStats.CompletedInspectionSpendPkr);
        Assert.Equal(6000m, custStats.CompletedJobSpendPkr);
        Assert.Equal(7500m, custStats.TotalSpentPkr);
    }

    [Fact]
    public async Task CancellationAndDoubleBookingAndAuthorization_EnforcedServerSide()
    {
        // 1. Pending inspection can be cancelled by customer
        int req1 = await CreateRequestAsync(UserCustomer, _serviceProvider, "Pending cancel test");
        var s1 = DateTime.UtcNow.AddDays(4);
        int i1 = await _repo.CreateInspectionAsync(new CreateInspectionCommand(
            req1, UserProvider, 800m, s1, s1.AddHours(1), "Inspect leak"));

        // Outsider cannot read or act on inspection
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _repo.GetInspectionDetailsAsync(i1, UserOutsider));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _repo.AcceptInspectionAsync(i1, UserOutsider));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _repo.CancelInspectionAsync(i1, UserOutsider, "Hack"));

        await _repo.CancelInspectionAsync(i1, UserCustomer, "Changed plans");
        var cancelled1 = await _repo.GetInspectionDetailsAsync(i1, UserCustomer);
        Assert.Equal(InspectionStatus.Cancelled, cancelled1!.Status);

        // 2. Accepted inspection can be cancelled & releases slot; double-booking against Jobs is blocked
        int req2 = await CreateRequestAsync(UserCustomer, _serviceProvider, "Overlap job");
        var s2 = DateTime.UtcNow.AddDays(5);
        int o2 = await _repo.CreateOfferAsync(new CreateOfferCommand(
            req2, UserProvider, 3000m, s2, s2.AddHours(2), "Regular job"));
        await _repo.AcceptOfferAsync(o2, UserCustomer);

        int req3 = await CreateRequestAsync(UserCustomer, _serviceProvider, "Overlap inspection");
        await Assert.ThrowsAsync<DoubleBookingException>(() =>
            _repo.CreateInspectionAsync(new CreateInspectionCommand(
                req3, UserProvider, 900m, s2.AddMinutes(30), s2.AddMinutes(90), "Overlaps job")));

        // Accepted inspection can be cancelled by customer before start
        int i3 = await _repo.CreateInspectionAsync(new CreateInspectionCommand(
            req3, UserProvider, 900m, s2.AddHours(3), s2.AddHours(4), "Non-overlapping"));
        await _repo.AcceptInspectionAsync(i3, UserCustomer);

        // Regular job overlap against Accepted inspection blocked
        int req4 = await CreateRequestAsync(UserCustomer, _serviceProvider, "Job overlaps inspection");
        int o4 = await _repo.CreateOfferAsync(new CreateOfferCommand(
            req4, UserProvider, 2000m, s2.AddHours(3).AddMinutes(15), s2.AddHours(4).AddMinutes(15), "Collides"));
        await Assert.ThrowsAsync<DoubleBookingException>(() => _repo.AcceptOfferAsync(o4, UserCustomer));

        // Cancelling accepted inspection unblocks the job slot
        await _repo.CancelInspectionAsync(i3, UserCustomer, "Rescheduling");
        int unblockedJobId = await _repo.AcceptOfferAsync(o4, UserCustomer);
        Assert.True(unblockedJobId > 0);
    }

    [Fact]
    public async Task ProviderCanStillCancelInProgressRegularJob_WhileCustomerCannot()
    {
        int reqId = await CreateRequestAsync(UserCustomer, _serviceProvider, "A1 cancel test");
        var start = DateTime.UtcNow.AddDays(6);
        int offerId = await _repo.CreateOfferAsync(new CreateOfferCommand(
            reqId, UserProvider, 2500m, start, start.AddHours(2), "Regular scope"));
        int jobId = await _repo.AcceptOfferAsync(offerId, UserCustomer);
        await _repo.StartJobAsync(jobId, UserProvider);

        await Assert.ThrowsAsync<IllegalTransitionException>(() =>
            _repo.CancelJobAsync(jobId, UserCustomer, "Customer tries cancel"));

        await _repo.CancelJobAsync(jobId, UserProvider, "Provider emergency cancel");
        var jobs = await _repo.GetMyJobsAsync(UserProvider, status: JobStatus.Cancelled, role: "provider");
        Assert.Contains(jobs.Items, j => j.JobId == jobId);
    }

    [Fact]
    public async Task InspectionStatusHistory_IsAppendOnly()
    {
        int reqId = await CreateRequestAsync(UserCustomer, _serviceProvider, "Append-only trigger check");
        var start = DateTime.UtcNow.AddDays(7);
        int inspId = await _repo.CreateInspectionAsync(new CreateInspectionCommand(
            reqId, UserProvider, 500m, start, start.AddHours(1), "Trigger check"));

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();
        await Assert.ThrowsAsync<SqlException>(() =>
            conn.ExecuteAsync("DELETE FROM InspectionStatusHistory WHERE inspection_id = @Id;", new { Id = inspId }));
        await Assert.ThrowsAsync<SqlException>(() =>
            conn.ExecuteAsync("UPDATE InspectionStatusHistory SET note = N'tampered' WHERE inspection_id = @Id;", new { Id = inspId }));
    }

    [Fact]
    public async Task DualRoleInspectionNotifications_DoNotLeakAcrossCustomerAndProviderViews()
    {
        // DualRole acts as PROVIDER on reqAsProv, and CUSTOMER on reqAsCust
        int reqAsProv = await CreateRequestAsync(UserCustomer, _serviceDual, "Dual is provider");
        var start = DateTime.UtcNow.AddDays(8);
        int inspAsProv = await _repo.CreateInspectionAsync(new CreateInspectionCommand(
            reqAsProv, UserDualRole, 1000m, start, start.AddHours(1), "Provider insp"));
        await _repo.AcceptInspectionAsync(inspAsProv, UserCustomer);
        await _repo.StartInspectionAsync(inspAsProv, UserDualRole);
        await _repo.CompleteInspectionAsync(inspAsProv, UserDualRole);

        int reqAsCust = await CreateRequestAsync(UserDualRole, _serviceOther, "Dual is customer");
        int inspAsCust = await _repo.CreateInspectionAsync(new CreateInspectionCommand(
            reqAsCust, UserOtherProv, 700m, start.AddDays(1), start.AddDays(1).AddHours(1), "Customer insp"));
        await _repo.AcceptInspectionAsync(inspAsCust, UserDualRole);

        var provNotifs = await _notifRepo.GetNotificationsAsync(UserDualRole, role: "provider", pageSize: 50);
        var custNotifs = await _notifRepo.GetNotificationsAsync(UserDualRole, role: "customer", pageSize: 50);

        Assert.Contains(provNotifs.Items, n => n.RelatedEntityId == inspAsProv);
        Assert.DoesNotContain(provNotifs.Items, n => n.RelatedEntityId == inspAsCust);

        Assert.Contains(custNotifs.Items, n => n.RelatedEntityId == inspAsCust);
        Assert.DoesNotContain(custNotifs.Items, n => n.RelatedEntityId == inspAsProv);
    }

    [Fact]
    public async Task FinalOfferDisallowedAfterFinalJobCompleted_AndCanSendFinalOfferIsFalse()
    {
        int reqId = await CreateRequestAsync(UserCustomer, _serviceProvider, "Final offer completed lifecycle");
        var inspStart = DateTime.UtcNow.AddDays(10);
        int inspId = await _repo.CreateInspectionAsync(new CreateInspectionCommand(
            reqId, UserProvider, 800m, inspStart, inspStart.AddHours(1), "Site diagnostic"));
        await _repo.AcceptInspectionAsync(inspId, UserCustomer);
        await _repo.StartInspectionAsync(inspId, UserProvider);
        await _repo.CompleteInspectionAsync(inspId, UserProvider);

        var beforeFinalOffer = await _repo.GetInspectionDetailsAsync(inspId, UserProvider);
        Assert.NotNull(beforeFinalOffer);
        Assert.True(beforeFinalOffer!.CanSendFinalOffer);

        var jobStart = DateTime.UtcNow.AddDays(11);
        int finalOfferId = await _repo.CreateFinalOfferFromInspectionAsync(
            new CreateFinalOfferFromInspectionCommand(
                inspId, UserProvider, 5000m, true, jobStart, jobStart.AddHours(2), "Full repair"));

        var afterFinalOffer = await _repo.GetInspectionDetailsAsync(inspId, UserProvider);
        Assert.False(afterFinalOffer!.CanSendFinalOffer);
        Assert.True(afterFinalOffer.HasLiveFinalOffer);

        int jobId = await _repo.AcceptOfferAsync(finalOfferId, UserCustomer);
        await _repo.StartJobAsync(jobId, UserProvider);
        await _repo.CompleteJobAsync(jobId, UserProvider);

        var afterJobComplete = await _repo.GetInspectionDetailsAsync(inspId, UserProvider);
        Assert.NotNull(afterJobComplete);
        Assert.False(afterJobComplete!.CanSendFinalOffer);
        Assert.Equal(jobId, afterJobComplete.JobId);
        Assert.Equal("Completed", afterJobComplete.JobStatus);

        var listed = await _repo.GetMyInspectionsAsync(UserProvider, role: "provider", pageSize: 50);
        var listItem = Assert.Single(listed.Items, i => i.InspectionId == inspId);
        Assert.False(listItem.CanSendFinalOffer);
        Assert.Equal("Completed", listItem.JobStatus);

        await Assert.ThrowsAsync<IllegalTransitionException>(() =>
            _repo.CreateFinalOfferFromInspectionAsync(
                new CreateFinalOfferFromInspectionCommand(
                    inspId, UserProvider, 4500m, false, jobStart.AddDays(1), jobStart.AddDays(1).AddHours(2), "Duplicate")));
    }

    private async Task<int> CreateRequestAsync(int customerId, int providerServiceId, string description)
    {
        return await _repo.CreateRequestAsync(new CreateRequestCommand(
            CustomerUserId: customerId,
            ProviderServiceId: providerServiceId,
            Description: description,
            LocationLabel: "Gulberg III",
            AddressText: "Test Street",
            Latitude: 31.5204,
            Longitude: 74.3587,
            LocationSource: "GPS",
            ScheduledStartUtc: DateTime.UtcNow.AddDays(2),
            ScheduledEndUtc: DateTime.UtcNow.AddDays(2).AddHours(2),
            BudgetMin: 500m,
            BudgetMax: 15000m));
    }

    private async Task SeedUsersAndServicesAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        await conn.ExecuteAsync(@"
            SET IDENTITY_INSERT AspNetUsers ON;
            INSERT INTO AspNetUsers (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                                     PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed,
                                     TwoFactorEnabled, LockoutEnabled, AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
            VALUES
                (779101, 'insp_c', 'INSP_C', 'insp_c@test.availync', 'INSP_C@TEST.AVAILYNC', 1, 'h', 's1', 'c1', 0, 0, 0, 0, 'Inspection Customer', 1, SYSUTCDATETIME()),
                (779102, 'insp_p', 'INSP_P', 'insp_p@test.availync', 'INSP_P@TEST.AVAILYNC', 1, 'h', 's2', 'c2', 0, 0, 0, 0, 'Inspection Provider', 1, SYSUTCDATETIME()),
                (779103, 'insp_o', 'INSP_O', 'insp_o@test.availync', 'INSP_O@TEST.AVAILYNC', 1, 'h', 's3', 'c3', 0, 0, 0, 0, 'Inspection Outsider', 1, SYSUTCDATETIME()),
                (779104, 'insp_d', 'INSP_D', 'insp_d@test.availync', 'INSP_D@TEST.AVAILYNC', 1, 'h', 's4', 'c4', 0, 0, 0, 0, 'Inspection Dual', 1, SYSUTCDATETIME()),
                (779105, 'insp_op', 'INSP_OP', 'insp_op@test.availync', 'INSP_OP@TEST.AVAILYNC', 1, 'h', 's5', 'c5', 0, 0, 0, 0, 'Inspection Other Prov', 1, SYSUTCDATETIME());
            SET IDENTITY_INSERT AspNetUsers OFF;");

        int[] providerIds = [UserProvider, UserDualRole, UserOtherProv];
        foreach (int pid in providerIds)
        {
            await conn.ExecuteAsync(@"
                INSERT INTO ProviderProfiles (user_id, bio, area_id, address_text, latitude, longitude, service_radius_km, claimed_experience_years, profile_status)
                VALUES (@PId, 'Inspection test provider', 1, 'Gulberg III', 31.5204, 74.3587, 15.0, 5, 'Active');

                INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
                SELECT @PId, days.DayOfWeek, 0, 1440
                FROM (VALUES (0),(1),(2),(3),(4),(5),(6)) AS days(DayOfWeek);",
                new { PId = pid });
        }

        _serviceProvider = await InsertServiceAsync(conn, UserProvider);
        _serviceDual = await InsertServiceAsync(conn, UserDualRole);
        _serviceOther = await InsertServiceAsync(conn, UserOtherProv);
    }

    private static async Task<int> InsertServiceAsync(SqlConnection conn, int providerId)
    {
        return await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO ProviderServices (provider_user_id, category_id, title, description, price_model, price_amount, is_active)
            VALUES (@PId, 1, 'Inspection Test Service', 'Service for inspection workflow tests', 'Fixed', 1000.00, 1);
            SELECT CAST(SCOPE_IDENTITY() AS INT);",
            new { PId = providerId });
    }

    private async Task CleanupTestDataAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        const string cleanupSql = @"
            IF OBJECT_ID(N'dbo.InspectionStatusHistory', N'U') IS NOT NULL
            BEGIN
                ALTER TABLE InspectionStatusHistory DISABLE TRIGGER TR_InspectionStatusHistory_AppendOnly;
                DELETE FROM InspectionStatusHistory WHERE changed_by_user_id IN @Ids;
                DELETE FROM InspectionStatusHistory WHERE inspection_id IN (
                    SELECT inspection_id FROM ServiceInspections WHERE customer_user_id IN @Ids OR provider_user_id IN @Ids
                );
                ALTER TABLE InspectionStatusHistory ENABLE TRIGGER TR_InspectionStatusHistory_AppendOnly;
            END;

            ALTER TABLE JobStatusHistory DISABLE TRIGGER TR_JobStatusHistory_AppendOnly;
            DELETE FROM JobStatusHistory WHERE changed_by_user_id IN @Ids;
            DELETE FROM JobStatusHistory WHERE job_id IN (SELECT job_id FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN @Ids));
            ALTER TABLE JobStatusHistory ENABLE TRIGGER TR_JobStatusHistory_AppendOnly;

            DELETE FROM NotificationOutbox WHERE recipient_user_id IN @Ids;
            DELETE FROM Notifications WHERE recipient_user_id IN @Ids;
            DELETE FROM NotificationPreferences WHERE user_id IN @Ids;
            DELETE FROM ConversationReports WHERE reported_by_user_id IN @Ids OR conversation_id IN (SELECT conversation_id FROM Conversations WHERE customer_user_id IN @Ids OR provider_user_id IN @Ids);
            DELETE FROM Conversations WHERE customer_user_id IN @Ids OR provider_user_id IN @Ids;

            DELETE FROM JobDestinationSnapshots WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN @Ids);
            DELETE FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN @Ids);
            DELETE FROM RequestOffers WHERE parent_offer_id IS NOT NULL AND (offered_by_user_id IN @Ids OR resolved_by_user_id IN @Ids);
            DELETE FROM RequestOffers WHERE offered_by_user_id IN @Ids OR resolved_by_user_id IN @Ids;
            IF OBJECT_ID(N'dbo.ServiceInspections', N'U') IS NOT NULL
                DELETE FROM ServiceInspections WHERE customer_user_id IN @Ids OR provider_user_id IN @Ids;
            DELETE FROM ServiceRequests WHERE customer_user_id IN @Ids;

            DELETE FROM ProviderAvailabilityRules WHERE provider_user_id IN @Ids;
            DELETE FROM ProviderServices WHERE provider_user_id IN @Ids;
            DELETE FROM ProviderProfiles WHERE user_id IN @Ids;
            DELETE FROM AspNetUsers WHERE Id IN @Ids;";

        await conn.ExecuteAsync(cleanupSql, new { Ids = AllTestUsers });
    }
}
