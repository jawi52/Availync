using Availync.Core.Models;
using Availync.Data;
using Availync.Data.Marketplace;
using Availync.Data.Marketplace.StateMachines;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.Marketplace;

[Collection("DatabaseIntegrationTests")]
public class MarketplaceRepositoryTests : IAsyncLifetime
{
    private readonly string _connectionString;
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly MarketplaceRepository _repo;

    // Dedicated test IDs to isolate integration test data
    private const int CustomerId = 777101;
    private const int ProviderId = 777102;
    private const int ThirdPartyId = 777103;
    private int _providerServiceId;

    public MarketplaceRepositoryTests()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<MarketplaceRepositoryTests>()
            .Build();

        _connectionString = config.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";

        _connectionFactory = new SqlConnectionFactory(_connectionString);
        _repo = new MarketplaceRepository(_connectionFactory);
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
    public async Task FullNegotiationAndJobLifecycle_SucceedsWithAuditHistory()
    {
        // 1. Customer creates request
        var createReqCmd = new CreateRequestCommand(
            CustomerUserId: CustomerId,
            ProviderServiceId: _providerServiceId,
            Description: "Repair kitchen electrical switchboard",
            LocationLabel: "Gulberg III",
            AddressText: "123 Main Blvd, Gulberg III, Lahore",
            Latitude: 31.5204,
            Longitude: 74.3587,
            LocationSource: "GPS",
            ScheduledStartUtc: DateTime.UtcNow.AddDays(2),
            ScheduledEndUtc: DateTime.UtcNow.AddDays(2).AddHours(2),
            BudgetMin: 1500m,
            BudgetMax: 3000m
        );

        int requestId = await _repo.CreateRequestAsync(createReqCmd);
        Assert.True(requestId > 0);

        var details = await _repo.GetRequestDetailsAsync(requestId, CustomerId);
        Assert.NotNull(details);
        Assert.Equal(RequestStatus.Open, details.Request.Status);
        Assert.Equal(CustomerId, details.Request.CustomerUserId);
        Assert.Equal("Repair kitchen electrical switchboard", details.Request.Description);
        Assert.Empty(details.Offers);
        Assert.Null(details.Job);

        // 2. Provider creates an initial offer
        var startUtc = DateTime.UtcNow.Date.AddDays(5).AddHours(10);
        var endUtc = startUtc.AddHours(2);
        var offerCmd = new CreateOfferCommand(
            RequestId: requestId,
            OfferedByUserId: ProviderId,
            PriceAmount: 2500m,
            ProposedStartUtc: startUtc,
            ProposedEndUtc: endUtc,
            ScopeDescription: "Full switchboard diagnosis and replacement"
        );

        int offerId1 = await _repo.CreateOfferAsync(offerCmd);
        Assert.True(offerId1 > 0);

        details = await _repo.GetRequestDetailsAsync(requestId, ProviderId);
        Assert.NotNull(details);
        Assert.Equal(RequestStatus.Negotiating, details.Request.Status);
        Assert.Single(details.Offers);
        Assert.Equal(OfferStatus.Pending, details.Offers[0].Status);
        Assert.Equal(2500m, details.Offers[0].PriceAmount);

        // 3. Customer counters the offer
        var counterCmd = new CounterOfferCommand(
            ParentOfferId: offerId1,
            OfferedByUserId: CustomerId,
            PriceAmount: 2000m,
            ProposedStartUtc: startUtc.AddHours(1),
            ProposedEndUtc: endUtc.AddHours(1),
            ScopeDescription: "Can we do 2000 PKR starting 1 hour later?"
        );

        int offerId2 = await _repo.CounterOfferAsync(counterCmd);
        Assert.True(offerId2 > 0);

        details = await _repo.GetRequestDetailsAsync(requestId, CustomerId);
        Assert.NotNull(details);
        Assert.Equal(2, details.Offers.Count);
        var parentOffer = details.Offers.First(o => o.OfferId == offerId1);
        var childOffer = details.Offers.First(o => o.OfferId == offerId2);
        Assert.Equal(OfferStatus.Countered, parentOffer.Status);
        Assert.Equal(OfferStatus.Pending, childOffer.Status);
        Assert.Equal(offerId1, childOffer.ParentOfferId);
        Assert.Equal(2000m, childOffer.PriceAmount);

        // 4. Provider accepts customer's counter-offer
        int jobId = await _repo.AcceptOfferAsync(offerId2, ProviderId);
        Assert.True(jobId > 0);

        details = await _repo.GetRequestDetailsAsync(requestId, CustomerId);
        Assert.NotNull(details);
        Assert.Equal(RequestStatus.Accepted, details.Request.Status);
        childOffer = details.Offers.First(o => o.OfferId == offerId2);
        Assert.Equal(OfferStatus.Accepted, childOffer.Status);

        Assert.NotNull(details.Job);
        Assert.Equal(jobId, details.Job.JobId);
        Assert.Equal(JobStatus.Accepted, details.Job.Status);
        Assert.Single(details.Job.History);
        Assert.Equal("Accepted", details.Job.History[0].ToStatus);
        Assert.Null(details.Job.History[0].FromStatus);

        // 5. Provider starts the job
        await _repo.StartJobAsync(jobId, ProviderId);
        details = await _repo.GetRequestDetailsAsync(requestId, CustomerId);
        Assert.NotNull(details?.Job);
        Assert.Equal(JobStatus.InProgress, details.Job.Status);
        Assert.Equal(2, details.Job.History.Count);
        Assert.Equal("InProgress", details.Job.History[1].ToStatus);
        Assert.Equal("Accepted", details.Job.History[1].FromStatus);

        // 6. Provider completes the job
        await _repo.CompleteJobAsync(jobId, ProviderId);
        details = await _repo.GetRequestDetailsAsync(requestId, CustomerId);
        Assert.NotNull(details?.Job);
        Assert.Equal(JobStatus.Completed, details.Job.Status);
        Assert.Equal(3, details.Job.History.Count);
        Assert.Equal("Completed", details.Job.History[2].ToStatus);
        Assert.Equal("InProgress", details.Job.History[2].FromStatus);
    }

    [Fact]
    public async Task RejectOffer_RevertsRequestToOpenState()
    {
        var createReqCmd = new CreateRequestCommand(
            CustomerUserId: CustomerId,
            ProviderServiceId: _providerServiceId,
            Description: "Repair door lock",
            LocationLabel: "DHA Phase 5",
            AddressText: null,
            Latitude: 31.5204,
            Longitude: 74.4000,
            LocationSource: "Area",
            ScheduledStartUtc: null,
            ScheduledEndUtc: null,
            BudgetMin: null,
            BudgetMax: null
        );
        int requestId = await _repo.CreateRequestAsync(createReqCmd);

        int offerId = await _repo.CreateOfferAsync(new CreateOfferCommand(
            RequestId: requestId,
            OfferedByUserId: ProviderId,
            PriceAmount: 1800m,
            ProposedStartUtc: DateTime.UtcNow.AddDays(3),
            ProposedEndUtc: DateTime.UtcNow.AddDays(3).AddHours(1),
            ScopeDescription: "Lock cylinder replacement"
        ));

        // Customer rejects offer
        await _repo.RejectOfferAsync(offerId, CustomerId);

        var details = await _repo.GetRequestDetailsAsync(requestId, CustomerId);
        Assert.NotNull(details);
        Assert.Equal(RequestStatus.Open, details.Request.Status);
        Assert.Equal(OfferStatus.Rejected, details.Offers[0].Status);
    }

    [Fact]
    public async Task WithdrawOffer_RevertsRequestToOpenState()
    {
        var createReqCmd = new CreateRequestCommand(
            CustomerUserId: CustomerId,
            ProviderServiceId: _providerServiceId,
            Description: "Fix kitchen tap",
            LocationLabel: "Johar Town",
            AddressText: null,
            Latitude: 31.5204,
            Longitude: 74.3587,
            LocationSource: "Area",
            ScheduledStartUtc: null,
            ScheduledEndUtc: null,
            BudgetMin: null,
            BudgetMax: null
        );
        int requestId = await _repo.CreateRequestAsync(createReqCmd);

        int offerId = await _repo.CreateOfferAsync(new CreateOfferCommand(
            RequestId: requestId,
            OfferedByUserId: ProviderId,
            PriceAmount: 1200m,
            ProposedStartUtc: DateTime.UtcNow.AddDays(4),
            ProposedEndUtc: DateTime.UtcNow.AddDays(4).AddHours(1),
            ScopeDescription: "Tap washer replacement"
        ));

        // Provider withdraws their own offer
        await _repo.WithdrawOfferAsync(offerId, ProviderId);

        var details = await _repo.GetRequestDetailsAsync(requestId, CustomerId);
        Assert.NotNull(details);
        Assert.Equal(RequestStatus.Open, details.Request.Status);
        Assert.Equal(OfferStatus.Withdrawn, details.Offers[0].Status);
    }

    [Fact]
    public async Task CancelRequest_ClosesPendingOfferAndCancelsRequest()
    {
        var createReqCmd = new CreateRequestCommand(
            CustomerUserId: CustomerId,
            ProviderServiceId: _providerServiceId,
            Description: "Geyser servicing",
            LocationLabel: "Model Town",
            AddressText: null,
            Latitude: 31.4800,
            Longitude: 74.3200,
            LocationSource: "GPS",
            ScheduledStartUtc: null,
            ScheduledEndUtc: null,
            BudgetMin: null,
            BudgetMax: null
        );
        int requestId = await _repo.CreateRequestAsync(createReqCmd);

        int offerId = await _repo.CreateOfferAsync(new CreateOfferCommand(
            RequestId: requestId,
            OfferedByUserId: ProviderId,
            PriceAmount: 2000m,
            ProposedStartUtc: DateTime.UtcNow.AddDays(4),
            ProposedEndUtc: DateTime.UtcNow.AddDays(4).AddHours(2),
            ScopeDescription: "Burner and thermostat check"
        ));

        // Customer cancels the request, rejecting provider's pending offer
        await _repo.CancelRequestAsync(requestId, CustomerId);

        var details = await _repo.GetRequestDetailsAsync(requestId, CustomerId);
        Assert.NotNull(details);
        Assert.Equal(RequestStatus.Cancelled, details.Request.Status);
        Assert.Equal(OfferStatus.Rejected, details.Offers[0].Status);
    }

    [Fact]
    public async Task CancelJob_EitherPartyCanCancelActiveJobWithReason()
    {
        var createReqCmd = new CreateRequestCommand(
            CustomerUserId: CustomerId,
            ProviderServiceId: _providerServiceId,
            Description: "AC Fan motor replacement",
            LocationLabel: "Gulberg",
            AddressText: null,
            Latitude: 31.5200,
            Longitude: 74.3500,
            LocationSource: "GPS",
            ScheduledStartUtc: null,
            ScheduledEndUtc: null,
            BudgetMin: null,
            BudgetMax: null
        );
        int requestId = await _repo.CreateRequestAsync(createReqCmd);

        int offerId = await _repo.CreateOfferAsync(new CreateOfferCommand(
            RequestId: requestId,
            OfferedByUserId: ProviderId,
            PriceAmount: 4000m,
            ProposedStartUtc: DateTime.UtcNow.AddDays(3),
            ProposedEndUtc: DateTime.UtcNow.AddDays(3).AddHours(2),
            ScopeDescription: "Replace fan capacitor and motor"
        ));

        int jobId = await _repo.AcceptOfferAsync(offerId, CustomerId);

        // Customer cancels job with reason
        await _repo.CancelJobAsync(jobId, CustomerId, "Customer had an urgent family emergency");

        var details = await _repo.GetRequestDetailsAsync(requestId, CustomerId);
        Assert.NotNull(details?.Job);
        Assert.Equal(JobStatus.Cancelled, details.Job.Status);
        Assert.Equal(2, details.Job.History.Count);
        Assert.Equal("Cancelled", details.Job.History[1].ToStatus);
        Assert.Contains("emergency", details.Job.History[1].Note);
    }

    [Fact]
    public async Task JobListsAndDashboards_AreScopedAndSummarizeCompletedOfferValue()
    {
        var emptyProviderDashboard = await _repo.GetProviderDashboardAsync(ProviderId);
        var emptyCustomerDashboard = await _repo.GetCustomerDashboardAsync(CustomerId);
        Assert.Equal(0, emptyProviderDashboard.TotalJobs);
        Assert.Equal(0m, emptyProviderDashboard.CompletedJobValuePkr);
        Assert.Equal(0, emptyCustomerDashboard.TotalRequests);
        Assert.Equal(0, emptyCustomerDashboard.TotalJobs);

        int requestId = await _repo.CreateRequestAsync(new CreateRequestCommand(
            CustomerUserId: CustomerId,
            ProviderServiceId: _providerServiceId,
            Description: "Repair a leaking kitchen pipe",
            LocationLabel: "Gulberg",
            AddressText: null,
            Latitude: 31.5204,
            Longitude: 74.3587,
            LocationSource: "GPS",
            ScheduledStartUtc: null,
            ScheduledEndUtc: null,
            BudgetMin: 1500m,
            BudgetMax: 2500m));

        int offerId = await _repo.CreateOfferAsync(new CreateOfferCommand(
            RequestId: requestId,
            OfferedByUserId: ProviderId,
            PriceAmount: 2000m,
            ProposedStartUtc: DateTime.UtcNow.AddDays(2),
            ProposedEndUtc: DateTime.UtcNow.AddDays(2).AddHours(1),
            ScopeDescription: "Replace damaged pipe section"));

        int jobId = await _repo.AcceptOfferAsync(offerId, CustomerId);
        await _repo.StartJobAsync(jobId, ProviderId);
        await _repo.CompleteJobAsync(jobId, ProviderId);

        var customerJobs = await _repo.GetMyJobsAsync(CustomerId);
        var providerJobs = await _repo.GetMyJobsAsync(ProviderId, JobStatus.Completed);
        var unrelatedJobs = await _repo.GetMyJobsAsync(ThirdPartyId);

        Assert.Equal(1, customerJobs.TotalCount);
        Assert.Equal(jobId, Assert.Single(customerJobs.Items).JobId);
        Assert.Equal(1, providerJobs.TotalCount);
        Assert.Equal(2000m, Assert.Single(providerJobs.Items).AgreedPrice);
        Assert.Empty(unrelatedJobs.Items);

        var customerDashboard = await _repo.GetCustomerDashboardAsync(CustomerId);
        Assert.Equal(1, customerDashboard.TotalRequests);
        Assert.Equal(1, customerDashboard.AcceptedRequests);
        Assert.Equal(1, customerDashboard.CompletedJobs);

        var providerDashboard = await _repo.GetProviderDashboardAsync(ProviderId);
        Assert.Equal(1, providerDashboard.CompletedJobs);
        Assert.Equal(2000m, providerDashboard.CompletedJobValuePkr);
        Assert.Equal(0m, providerDashboard.ActiveJobValuePkr);

        var adminDashboard = await _repo.GetAdminDashboardAsync();
        Assert.True(adminDashboard.TotalUsers >= 3);
        Assert.True(adminDashboard.TotalJobs >= 1);
        Assert.True(adminDashboard.CompletedJobs >= 1);
    }

    [Fact]
    public async Task SecurityAndOwnershipChecks_PreventUnauthorizedOperations()
    {
        var createReqCmd = new CreateRequestCommand(
            CustomerUserId: CustomerId,
            ProviderServiceId: _providerServiceId,
            Description: "Ceiling fan installation",
            LocationLabel: "Gulberg",
            AddressText: null,
            Latitude: 31.5200,
            Longitude: 74.3500,
            LocationSource: "GPS",
            ScheduledStartUtc: null,
            ScheduledEndUtc: null,
            BudgetMin: null,
            BudgetMax: null
        );
        int requestId = await _repo.CreateRequestAsync(createReqCmd);

        int offerId = await _repo.CreateOfferAsync(new CreateOfferCommand(
            RequestId: requestId,
            OfferedByUserId: ProviderId,
            PriceAmount: 1500m,
            ProposedStartUtc: DateTime.UtcNow.AddDays(2),
            ProposedEndUtc: DateTime.UtcNow.AddDays(2).AddHours(1),
            ScopeDescription: "Mount and balance ceiling fan"
        ));

        // 1. Third party cannot view details
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _repo.GetRequestDetailsAsync(requestId, ThirdPartyId));

        // 2. Creator cannot accept own offer
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _repo.AcceptOfferAsync(offerId, ProviderId));

        // 3. Third party cannot accept offer
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _repo.AcceptOfferAsync(offerId, ThirdPartyId));

        // 4. Creator cannot reject own offer (must withdraw instead)
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _repo.RejectOfferAsync(offerId, ProviderId));

        // 5. Non-creator cannot withdraw someone else's offer
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _repo.WithdrawOfferAsync(offerId, CustomerId));
    }

    private async Task SeedBaseTestDataAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        // 1. Users
        const string insertUsersSql = @"
            SET IDENTITY_INSERT AspNetUsers ON;
            INSERT INTO AspNetUsers (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, 
                                     PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed, 
                                     TwoFactorEnabled, LockoutEnabled, AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
            VALUES 
                (@CId, 'cust777101', 'CUST777101', 'cust777101@test.availync', 'CUST777101@TEST.AVAILYNC', 1, 
                 'hash', 'stamp1', 'stamp2', 0, 0, 0, 0, 'Test Customer 777', 1, SYSUTCDATETIME()),
                (@PId, 'prov777102', 'PROV777102', 'prov777102@test.availync', 'PROV777102@TEST.AVAILYNC', 1, 
                 'hash', 'stamp3', 'stamp4', 0, 0, 0, 0, 'Test Provider 777', 1, SYSUTCDATETIME()),
                (@TId, 'third777103', 'THIRD777103', 'third777103@test.availync', 'THIRD777103@TEST.AVAILYNC', 1, 
                 'hash', 'stamp5', 'stamp6', 0, 0, 0, 0, 'Test Third Party 777', 1, SYSUTCDATETIME());
            SET IDENTITY_INSERT AspNetUsers OFF;
        ";
        await conn.ExecuteAsync(insertUsersSql, new { CId = CustomerId, PId = ProviderId, TId = ThirdPartyId });

        // 2. ProviderProfile
        const string insertProfileSql = @"
            INSERT INTO ProviderProfiles (user_id, bio, area_id, address_text, latitude, longitude, service_radius_km, claimed_experience_years, profile_status)
            VALUES (@PId, 'Professional electrician in Lahore', 1, 'Gulberg III', 31.5204, 74.3587, 10.0, 5, 'Active');
        ";
        await conn.ExecuteAsync(insertProfileSql, new { PId = ProviderId });

        // Acceptance revalidates the live weekly schedule; test providers are available all week.
        await conn.ExecuteAsync(@"
            INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
            SELECT @PId, days.DayOfWeek, 0, 1440
            FROM (VALUES (0),(1),(2),(3),(4),(5),(6)) AS days(DayOfWeek);",
            new { PId = ProviderId });

        // 3. ProviderService
        const string insertServiceSql = @"
            INSERT INTO ProviderServices (provider_user_id, category_id, title, description, price_model, price_amount, is_active)
            VALUES (@PId, 1, 'Electrician Services', 'Complete electrical installations and repairs', 'Fixed', 2000.00, 1);
            SELECT SCOPE_IDENTITY();
        ";
        _providerServiceId = await conn.ExecuteScalarAsync<int>(insertServiceSql, new { PId = ProviderId });
    }

    private async Task CleanupTestDataAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        const string cleanupSql = @"
            ALTER TABLE JobStatusHistory DISABLE TRIGGER TR_JobStatusHistory_AppendOnly;
            DELETE FROM JobStatusHistory WHERE changed_by_user_id IN (@CId, @PId, @TId);
            DELETE FROM JobStatusHistory WHERE job_id IN (SELECT job_id FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@CId, @PId, @TId)));
            ALTER TABLE JobStatusHistory ENABLE TRIGGER TR_JobStatusHistory_AppendOnly;

            DELETE FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@CId, @PId, @TId));
            DELETE FROM RequestOffers WHERE parent_offer_id IS NOT NULL AND (offered_by_user_id IN (@CId, @PId, @TId) OR resolved_by_user_id IN (@CId, @PId, @TId));
            DELETE FROM RequestOffers WHERE offered_by_user_id IN (@CId, @PId, @TId) OR resolved_by_user_id IN (@CId, @PId, @TId);
            DELETE FROM ServiceRequests WHERE customer_user_id IN (@CId, @PId, @TId);

            DELETE FROM ProviderServices WHERE provider_user_id IN (@CId, @PId, @TId);
            DELETE FROM ProviderProfiles WHERE user_id IN (@CId, @PId, @TId);
            DELETE FROM AspNetUsers WHERE Id IN (@CId, @PId, @TId);
        ";
        await conn.ExecuteAsync(cleanupSql, new { CId = CustomerId, PId = ProviderId, TId = ThirdPartyId });
    }
}
