using System.Security.Claims;
using Availync.Api.Auth;
using Availync.Api.Marketplace.Controllers;
using Availync.Core.Models;
using Availync.Data;
using Availync.Data.Marketplace;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.Marketplace;

[Collection("DatabaseIntegrationTests")]
[Trait("Category", "DatabaseIntegration")]
public sealed class DashboardFinancialSeparationTests : IAsyncLifetime
{
    private readonly string _connectionString;
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly MarketplaceRepository _repo;

    // Dedicated test user IDs covering all 5 scenarios
    private const int UserAProviderOnly = 778101;
    private const int UserBCustomer = 778102;
    private const int UserCCustomerOnly = 778103;
    private const int UserDProvider = 778104;
    private const int UserEDualRole = 778105;
    private const int UserFCustomer = 778106;
    private const int UserGProvider = 778107;
    private const int UserHStatusCustomer = 778108;

    private static readonly int[] AllTestUsers =
    [
        UserAProviderOnly,
        UserBCustomer,
        UserCCustomerOnly,
        UserDProvider,
        UserEDualRole,
        UserFCustomer,
        UserGProvider,
        UserHStatusCustomer
    ];

    private int _serviceA;
    private int _serviceD;
    private int _serviceE;
    private int _serviceG;

    public DashboardFinancialSeparationTests()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<DashboardFinancialSeparationTests>()
            .AddEnvironmentVariables()
            .Build();

        _connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? config.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";

        _connectionFactory = new SqlConnectionFactory(_connectionString);
        _repo = new MarketplaceRepository(_connectionFactory);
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
    public async Task Scenario1_ProviderOnly_DoesNotLeakEarningsIntoCustomerSpending()
    {
        int jobId = await CreateCompletedJobAsync(UserBCustomer, _serviceA, UserAProviderOnly, 5000m, "Provider-only completed job");
        Assert.True(jobId > 0);

        var providerStats = await _repo.GetProviderDashboardAsync(UserAProviderOnly);
        var customerStats = await _repo.GetCustomerDashboardAsync(UserAProviderOnly);

        Assert.Equal(5000m, providerStats.CompletedJobValuePkr);
        Assert.Equal(0m, customerStats.TotalSpentPkr);
        Assert.Equal(0m, customerStats.ActiveCommittedSpendPkr);
        Assert.Equal(0, customerStats.CompletedJobs);

        var asCustomer = await _repo.GetMyJobsAsync(UserAProviderOnly, role: "customer");
        var asProvider = await _repo.GetMyJobsAsync(UserAProviderOnly, role: "provider");

        Assert.Empty(asCustomer.Items);
        Assert.Single(asProvider.Items);
        Assert.Equal(5000m, asProvider.Items[0].AgreedPrice);
        Assert.Equal(UserAProviderOnly, asProvider.Items[0].ProviderUserId);
    }

    [Fact]
    public async Task Scenario2_CustomerOnly_ShowsSpentZeroProviderEarnings()
    {
        await CreateCompletedJobAsync(UserCCustomerOnly, _serviceD, UserDProvider, 3000m, "Customer-only completed job");

        var customerStats = await _repo.GetCustomerDashboardAsync(UserCCustomerOnly);
        var providerStats = await _repo.GetProviderDashboardAsync(UserCCustomerOnly);

        Assert.Equal(3000m, customerStats.TotalSpentPkr);
        Assert.Equal(3000m, customerStats.SpentLast30DaysPkr);
        Assert.Equal(1, customerStats.CompletedJobs);
        Assert.Equal(0m, providerStats.CompletedJobValuePkr);

        var asCustomer = await _repo.GetMyJobsAsync(UserCCustomerOnly, role: "customer");
        var asProvider = await _repo.GetMyJobsAsync(UserCCustomerOnly, role: "provider");

        Assert.Single(asCustomer.Items);
        Assert.Empty(asProvider.Items);
    }

    [Fact]
    public async Task Scenario3_DualRole_SeparatesProviderEarningsFromCustomerSpending()
    {
        // User E earns PKR 7,000 as Provider for User F
        await CreateCompletedJobAsync(UserFCustomer, _serviceE, UserEDualRole, 7000m, "Dual-role provider job");
        // User E spends PKR 2,000 as Customer hiring Provider G
        await CreateCompletedJobAsync(UserEDualRole, _serviceG, UserGProvider, 2000m, "Dual-role customer job");

        var providerStats = await _repo.GetProviderDashboardAsync(UserEDualRole);
        var customerStats = await _repo.GetCustomerDashboardAsync(UserEDualRole);

        Assert.Equal(7000m, providerStats.CompletedJobValuePkr);
        Assert.Equal(1, providerStats.CompletedJobs);

        Assert.Equal(2000m, customerStats.TotalSpentPkr);
        Assert.Equal(2000m, customerStats.SpentLast30DaysPkr);
        Assert.Equal(1, customerStats.CompletedJobs);

        var providerJobs = await _repo.GetMyJobsAsync(UserEDualRole, role: "provider");
        var customerJobs = await _repo.GetMyJobsAsync(UserEDualRole, role: "customer");

        Assert.Single(providerJobs.Items);
        Assert.Equal(7000m, providerJobs.Items[0].AgreedPrice);
        Assert.Equal(UserEDualRole, providerJobs.Items[0].ProviderUserId);

        Assert.Single(customerJobs.Items);
        Assert.Equal(2000m, customerJobs.Items[0].AgreedPrice);
        Assert.Equal(UserEDualRole, customerJobs.Items[0].CustomerUserId);
    }

    [Fact]
    public async Task Scenario4_MultipleStatuses_OnlyCompletedCountsAsSpentOrEarned()
    {
        // Completed: 4,000
        await CreateCompletedJobAsync(UserHStatusCustomer, _serviceD, UserDProvider, 4000m, "Status completed");

        // Active (InProgress): 1,500
        int activeReq = await CreateRequestAsync(UserHStatusCustomer, _serviceD, "Status active");
        int activeOffer = await _repo.CreateOfferAsync(new CreateOfferCommand(
            activeReq, UserDProvider, 1500m, DateTime.UtcNow.AddDays(3), DateTime.UtcNow.AddDays(3).AddHours(2), "Active scope"));
        int activeJob = await _repo.AcceptOfferAsync(activeOffer, UserHStatusCustomer);
        await _repo.StartJobAsync(activeJob, UserDProvider);

        // Cancelled: 2,500
        int cancelReq = await CreateRequestAsync(UserHStatusCustomer, _serviceD, "Status cancelled");
        int cancelOffer = await _repo.CreateOfferAsync(new CreateOfferCommand(
            cancelReq, UserDProvider, 2500m, DateTime.UtcNow.AddDays(4), DateTime.UtcNow.AddDays(4).AddHours(2), "Cancel scope"));
        int cancelJob = await _repo.AcceptOfferAsync(cancelOffer, UserHStatusCustomer);
        await _repo.CancelJobAsync(cancelJob, UserHStatusCustomer, "No longer needed");

        // Rejected offer: 5,000 (no job)
        int rejReq = await CreateRequestAsync(UserHStatusCustomer, _serviceD, "Status rejected");
        int rejOffer = await _repo.CreateOfferAsync(new CreateOfferCommand(
            rejReq, UserDProvider, 5000m, DateTime.UtcNow.AddDays(5), DateTime.UtcNow.AddDays(5).AddHours(2), "Rejected scope"));
        await _repo.RejectOfferAsync(rejOffer, UserHStatusCustomer);

        // Pending offer: 4,000 (no job)
        int pendReq = await CreateRequestAsync(UserHStatusCustomer, _serviceD, "Status pending");
        await _repo.CreateOfferAsync(new CreateOfferCommand(
            pendReq, UserDProvider, 4000m, DateTime.UtcNow.AddDays(6), DateTime.UtcNow.AddDays(6).AddHours(2), "Pending scope"));

        var custStats = await _repo.GetCustomerDashboardAsync(UserHStatusCustomer);
        var provStats = await _repo.GetProviderDashboardAsync(UserDProvider);

        Assert.Equal(4000m, custStats.TotalSpentPkr);
        Assert.Equal(1500m, custStats.ActiveCommittedSpendPkr);
        Assert.Equal(1, custStats.CompletedJobs);
        Assert.Equal(1, custStats.InProgressJobs);
        Assert.Equal(1, custStats.CancelledJobs);
        Assert.Equal(5, custStats.TotalRequests);

        Assert.Equal(4000m, provStats.CompletedJobValuePkr);
        Assert.Equal(1500m, provStats.ActiveJobValuePkr);
        Assert.Equal(1, provStats.CompletedJobs);
    }

    [Fact]
    public async Task Scenario5_ControllerIsolationAndInvalidRoleRejected()
    {
        await CreateCompletedJobAsync(UserFCustomer, _serviceE, UserEDualRole, 7000m, "Isolation provider job");
        await CreateCompletedJobAsync(UserEDualRole, _serviceG, UserGProvider, 2000m, "Isolation customer job");

        var controllerForE = new DashboardController(_repo, new StubCurrentUser(UserEDualRole));
        var custResult = Assert.IsType<OkObjectResult>(await controllerForE.GetCustomerDashboard(CancellationToken.None));
        var custDto = Assert.IsType<CustomerDashboardStatsDto>(custResult.Value);
        Assert.Equal(2000m, custDto.TotalSpentPkr);

        var provResult = Assert.IsType<OkObjectResult>(await controllerForE.GetProviderDashboard(CancellationToken.None));
        var completedProp = provResult.Value!.GetType().GetProperty("CompletedJobValuePkr")!;
        Assert.Equal(7000m, (decimal)completedProp.GetValue(provResult.Value)!);

        var jobsController = new JobsController(_repo, new StubCurrentUser(UserEDualRole));
        var badRole = await jobsController.GetMyJobs(role: "admin");
        Assert.IsType<BadRequestObjectResult>(badRole);

        var customerOnlyRes = Assert.IsType<OkObjectResult>(await jobsController.GetMyJobs(role: "customer"));
        var customerPage = Assert.IsType<PagedResult<JobListItemDto>>(customerOnlyRes.Value);
        Assert.Single(customerPage.Items);
        Assert.All(customerPage.Items, j => Assert.Equal(UserEDualRole, j.CustomerUserId));

        var providerOnlyRes = Assert.IsType<OkObjectResult>(await jobsController.GetMyJobs(role: "provider"));
        var providerPage = Assert.IsType<PagedResult<JobListItemDto>>(providerOnlyRes.Value);
        Assert.Single(providerPage.Items);
        Assert.All(providerPage.Items, j => Assert.Equal(UserEDualRole, j.ProviderUserId));

        // User A cannot see User E's jobs or financials
        var jobsForA = await _repo.GetMyJobsAsync(UserAProviderOnly);
        Assert.Empty(jobsForA.Items);
        var custForA = await _repo.GetCustomerDashboardAsync(UserAProviderOnly);
        Assert.Equal(0m, custForA.TotalSpentPkr);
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

    private async Task<int> CreateCompletedJobAsync(int customerId, int providerServiceId, int providerId, decimal amount, string description)
    {
        int reqId = await CreateRequestAsync(customerId, providerServiceId, description);
        int offerId = await _repo.CreateOfferAsync(new CreateOfferCommand(
            RequestId: reqId,
            OfferedByUserId: providerId,
            PriceAmount: amount,
            ProposedStartUtc: DateTime.UtcNow.AddDays(2),
            ProposedEndUtc: DateTime.UtcNow.AddDays(2).AddHours(2),
            ScopeDescription: description));
        int jobId = await _repo.AcceptOfferAsync(offerId, customerId);
        await _repo.StartJobAsync(jobId, providerId);
        await _repo.CompleteJobAsync(jobId, providerId);
        return jobId;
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
                (778101, 'fin_a', 'FIN_A', 'fin_a@test.availync', 'FIN_A@TEST.AVAILYNC', 1, 'h', 's1', 'c1', 0, 0, 0, 0, 'User A Provider', 1, SYSUTCDATETIME()),
                (778102, 'fin_b', 'FIN_B', 'fin_b@test.availync', 'FIN_B@TEST.AVAILYNC', 1, 'h', 's2', 'c2', 0, 0, 0, 0, 'User B Customer', 1, SYSUTCDATETIME()),
                (778103, 'fin_c', 'FIN_C', 'fin_c@test.availync', 'FIN_C@TEST.AVAILYNC', 1, 'h', 's3', 'c3', 0, 0, 0, 0, 'User C Customer', 1, SYSUTCDATETIME()),
                (778104, 'fin_d', 'FIN_D', 'fin_d@test.availync', 'FIN_D@TEST.AVAILYNC', 1, 'h', 's4', 'c4', 0, 0, 0, 0, 'User D Provider', 1, SYSUTCDATETIME()),
                (778105, 'fin_e', 'FIN_E', 'fin_e@test.availync', 'FIN_E@TEST.AVAILYNC', 1, 'h', 's5', 'c5', 0, 0, 0, 0, 'User E Dual Role', 1, SYSUTCDATETIME()),
                (778106, 'fin_f', 'FIN_F', 'fin_f@test.availync', 'FIN_F@TEST.AVAILYNC', 1, 'h', 's6', 'c6', 0, 0, 0, 0, 'User F Customer', 1, SYSUTCDATETIME()),
                (778107, 'fin_g', 'FIN_G', 'fin_g@test.availync', 'FIN_G@TEST.AVAILYNC', 1, 'h', 's7', 'c7', 0, 0, 0, 0, 'User G Provider', 1, SYSUTCDATETIME()),
                (778108, 'fin_h', 'FIN_H', 'fin_h@test.availync', 'FIN_H@TEST.AVAILYNC', 1, 'h', 's8', 'c8', 0, 0, 0, 0, 'User H Statuses', 1, SYSUTCDATETIME());
            SET IDENTITY_INSERT AspNetUsers OFF;");

        int[] providerIds = [UserAProviderOnly, UserDProvider, UserEDualRole, UserGProvider];
        foreach (int pid in providerIds)
        {
            await conn.ExecuteAsync(@"
                INSERT INTO ProviderProfiles (user_id, bio, area_id, address_text, latitude, longitude, service_radius_km, claimed_experience_years, profile_status)
                VALUES (@PId, 'Financial test provider', 1, 'Gulberg III', 31.5204, 74.3587, 15.0, 5, 'Active');

                INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
                SELECT @PId, days.DayOfWeek, 0, 1440
                FROM (VALUES (0),(1),(2),(3),(4),(5),(6)) AS days(DayOfWeek);",
                new { PId = pid });
        }

        _serviceA = await InsertServiceAsync(conn, UserAProviderOnly);
        _serviceD = await InsertServiceAsync(conn, UserDProvider);
        _serviceE = await InsertServiceAsync(conn, UserEDualRole);
        _serviceG = await InsertServiceAsync(conn, UserGProvider);
    }

    private static async Task<int> InsertServiceAsync(SqlConnection conn, int providerId)
    {
        return await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO ProviderServices (provider_user_id, category_id, title, description, price_model, price_amount, is_active)
            VALUES (@PId, 1, 'Financial Test Service', 'Test service for financial separation', 'Fixed', 1000.00, 1);
            SELECT CAST(SCOPE_IDENTITY() AS INT);",
            new { PId = providerId });
    }

    private async Task CleanupTestDataAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        const string cleanupSql = @"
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
            DELETE FROM ServiceRequests WHERE customer_user_id IN @Ids;

            DELETE FROM ProviderAvailabilityRules WHERE provider_user_id IN @Ids;
            DELETE FROM ProviderServices WHERE provider_user_id IN @Ids;
            DELETE FROM ProviderProfiles WHERE user_id IN @Ids;
            DELETE FROM AspNetUsers WHERE Id IN @Ids;";

        await conn.ExecuteAsync(cleanupSql, new { Ids = AllTestUsers });
    }

    private sealed class StubCurrentUser(int userId) : ICurrentUser
    {
        public int? UserId => userId;
        public string? Email => $"user{userId}@test.availync";
        public bool IsAuthenticated => true;
        public IEnumerable<string> Roles => ["Customer", "Provider"];
        public int RequireUserId() => userId;
    }
}

// Integration-tests strict customer spending versus provider earnings separation for dual-role accounts.
