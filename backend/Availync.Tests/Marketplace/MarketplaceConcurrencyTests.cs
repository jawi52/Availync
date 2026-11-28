using System.Collections.Concurrent;
using Availync.Core.Models;
using Availync.Data;
using Availync.Data.Marketplace;
using Availync.Data.Marketplace.StateMachines;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.Marketplace;

[Collection("DatabaseIntegrationTests")]
public class MarketplaceConcurrencyTests : IAsyncLifetime
{
    private readonly string _connectionString;
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly MarketplaceRepository _repo;

    // Dedicated test IDs for concurrency isolation
    private const int Customer1Id = 778001;
    private const int Customer2Id = 778002;
    private const int Provider1Id = 778003;
    private const int Provider2Id = 778004;

    private int _provider1ServiceId;
    private int _provider2ServiceId;

    public MarketplaceConcurrencyTests()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<MarketplaceConcurrencyTests>()
            .Build();

        _connectionString = config.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";

        _connectionFactory = new SqlConnectionFactory(_connectionString);
        _repo = new MarketplaceRepository(_connectionFactory);
    }

    public async Task InitializeAsync()
    {
        await CleanupAllTestDataAsync();
        await SeedBaseTestDataAsync();
    }

    public async Task DisposeAsync()
    {
        await CleanupAllTestDataAsync();
    }

    /// <summary>
    /// Requirement (1): 20 simultaneous accepts of the same offer give exactly one job
    /// and one history row; the other 19 fail with concurrency conflict.
    /// Tested 50 times.
    /// </summary>
    [Fact]
    public async Task Concurrency1_TwentySimultaneousAccepts_ProduceExactlyOneJob_Repeated50Times()
    {
        const int iterations = 50;
        const int concurrentCallers = 20;

        for (int iter = 0; iter < iterations; iter++)
        {
            int requestId = await CreateTestRequestAsync(Customer1Id, _provider1ServiceId);
            int offerId = await CreateTestOfferAsync(requestId, Provider1Id, 2500m,
                DateTime.UtcNow.AddDays(10 + iter).AddHours(9),
                DateTime.UtcNow.AddDays(10 + iter).AddHours(11));

            var successJobs = new ConcurrentBag<int>();
            var conflictErrors = new ConcurrentBag<Exception>();

            var tasks = Enumerable.Range(0, concurrentCallers).Select(async _ =>
            {
                try
                {
                    int jobId = await _repo.AcceptOfferAsync(offerId, Customer1Id);
                    successJobs.Add(jobId);
                }
                catch (Exception ex) when (ex is ConcurrencyConflictException or MarketplaceException or IllegalTransitionException)
                {
                    conflictErrors.Add(ex);
                }
            });

            await Task.WhenAll(tasks);

            // Assertions
            Assert.Single(successJobs);
            Assert.Equal(concurrentCallers - 1, conflictErrors.Count);

            int bookedJobId = successJobs.First();
            await using var conn = new SqlConnection(_connectionString);
            await conn.OpenAsync();

            int jobCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM Jobs WHERE accepted_offer_id = @OfferId", new { OfferId = offerId });
            Assert.Equal(1, jobCount);

            int historyCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM JobStatusHistory WHERE job_id = @JobId AND to_status = 'Accepted'", new { JobId = bookedJobId });
            Assert.Equal(1, historyCount);

            await CleanupIterationDataAsync(requestId);
        }
    }

    /// <summary>
    /// Requirement (2): Accept versus counter on the same offer gives exactly one outcome.
    /// Tested 50 times.
    /// </summary>
    [Fact]
    public async Task Concurrency2_AcceptVersusCounter_ProducesExactlyOneWinner_Repeated50Times()
    {
        const int iterations = 50;

        for (int iter = 0; iter < iterations; iter++)
        {
            int requestId = await CreateTestRequestAsync(Customer1Id, _provider1ServiceId);
            DateTime start = DateTime.UtcNow.AddDays(15 + iter).AddHours(10);
            DateTime end = start.AddHours(2);

            int offerId = await CreateTestOfferAsync(requestId, Provider1Id, 3000m, start, end);

            bool acceptWon = false;
            bool counterWon = false;
            Exception? acceptEx = null;
            Exception? counterEx = null;

            var acceptTask = Task.Run(async () =>
            {
                try
                {
                    await _repo.AcceptOfferAsync(offerId, Customer1Id);
                    acceptWon = true;
                }
                catch (Exception ex)
                {
                    acceptEx = ex;
                }
            });

            var counterTask = Task.Run(async () =>
            {
                try
                {
                    await _repo.CounterOfferAsync(new CounterOfferCommand(
                        ParentOfferId: offerId,
                        OfferedByUserId: Customer1Id,
                        PriceAmount: 2800m,
                        ProposedStartUtc: start.AddHours(1),
                        ProposedEndUtc: end.AddHours(1),
                        ScopeDescription: "Counter proposal"
                    ));
                    counterWon = true;
                }
                catch (Exception ex)
                {
                    counterEx = ex;
                }
            });

            await Task.WhenAll(acceptTask, counterTask);

            // Exactly one must win
            Assert.True(acceptWon ^ counterWon, $"Iteration {iter}: Expected either accept or counter to win, but acceptWon={acceptWon}, counterWon={counterWon}. AcceptEx: {acceptEx?.Message}, CounterEx: {counterEx?.Message}");

            await CleanupIterationDataAsync(requestId);
        }
    }

    /// <summary>
    /// Requirement (3): Two requests for the same provider with overlapping windows accepted
    /// at the same moment give exactly one job (double-booking prevented).
    /// Tested 50 times.
    /// </summary>
    [Fact]
    public async Task Concurrency3_OverlappingWindowsForSameProvider_AllowsOnlyOneJob_Repeated50Times()
    {
        const int iterations = 50;

        for (int iter = 0; iter < iterations; iter++)
        {
            int req1 = await CreateTestRequestAsync(Customer1Id, _provider1ServiceId);
            int req2 = await CreateTestRequestAsync(Customer2Id, _provider1ServiceId);

            // Overlapping windows: [10:00, 12:00] and [11:00, 13:00]
            DateTime baseTime = DateTime.UtcNow.Date.AddDays(20 + iter).AddHours(10);
            int offer1 = await CreateTestOfferAsync(req1, Provider1Id, 2000m, baseTime, baseTime.AddHours(2));
            int offer2 = await CreateTestOfferAsync(req2, Provider1Id, 2200m, baseTime.AddHours(1), baseTime.AddHours(3));

            int successCount = 0;
            int doubleBookingCount = 0;

            var task1 = Task.Run(async () =>
            {
                try
                {
                    await _repo.AcceptOfferAsync(offer1, Customer1Id);
                    Interlocked.Increment(ref successCount);
                }
                catch (DoubleBookingException)
                {
                    Interlocked.Increment(ref doubleBookingCount);
                }
            });

            var task2 = Task.Run(async () =>
            {
                try
                {
                    await _repo.AcceptOfferAsync(offer2, Customer2Id);
                    Interlocked.Increment(ref successCount);
                }
                catch (DoubleBookingException)
                {
                    Interlocked.Increment(ref doubleBookingCount);
                }
            });

            await Task.WhenAll(task1, task2);

            Assert.Equal(1, successCount);
            Assert.Equal(1, doubleBookingCount);

            await CleanupIterationDataAsync(req1);
            await CleanupIterationDataAsync(req2);
        }
    }

    /// <summary>
    /// Requirement (4): Non-overlapping windows for the same provider give two jobs.
    /// Tested 50 times.
    /// </summary>
    [Fact]
    public async Task Concurrency4_NonOverlappingWindows_BothSucceed_Repeated50Times()
    {
        const int iterations = 50;

        for (int iter = 0; iter < iterations; iter++)
        {
            int req1 = await CreateTestRequestAsync(Customer1Id, _provider1ServiceId);
            int req2 = await CreateTestRequestAsync(Customer2Id, _provider1ServiceId);

            // Non-overlapping: [09:00, 11:00] and [11:00, 13:00] (half-open intervals do not conflict)
            DateTime baseTime = DateTime.UtcNow.Date.AddDays(25 + iter).AddHours(9);
            int offer1 = await CreateTestOfferAsync(req1, Provider1Id, 2000m, baseTime, baseTime.AddHours(2));
            int offer2 = await CreateTestOfferAsync(req2, Provider1Id, 2200m, baseTime.AddHours(2), baseTime.AddHours(4));

            var task1 = _repo.AcceptOfferAsync(offer1, Customer1Id);
            var task2 = _repo.AcceptOfferAsync(offer2, Customer2Id);

            int[] jobIds = await Task.WhenAll(task1, task2);

            Assert.Equal(2, jobIds.Length);
            Assert.True(jobIds[0] > 0);
            Assert.True(jobIds[1] > 0);
            Assert.NotEqual(jobIds[0], jobIds[1]);

            await CleanupIterationDataAsync(req1);
            await CleanupIterationDataAsync(req2);
        }
    }

    /// <summary>
    /// Requirement (5): Two different providers accepted concurrently both succeed (no over-serialization).
    /// Tested 50 times.
    /// </summary>
    [Fact]
    public async Task Concurrency5_DifferentProvidersConcurrentAccept_BothSucceed_Repeated50Times()
    {
        const int iterations = 50;

        for (int iter = 0; iter < iterations; iter++)
        {
            int req1 = await CreateTestRequestAsync(Customer1Id, _provider1ServiceId);
            int req2 = await CreateTestRequestAsync(Customer2Id, _provider2ServiceId);

            // Same time window, but different providers: MUST both succeed without serializing each other!
            DateTime baseTime = DateTime.UtcNow.Date.AddDays(30 + iter).AddHours(14);
            int offer1 = await CreateTestOfferAsync(req1, Provider1Id, 2000m, baseTime, baseTime.AddHours(2));
            int offer2 = await CreateTestOfferAsync(req2, Provider2Id, 2500m, baseTime, baseTime.AddHours(2));

            var task1 = _repo.AcceptOfferAsync(offer1, Customer1Id);
            var task2 = _repo.AcceptOfferAsync(offer2, Customer2Id);

            int[] jobIds = await Task.WhenAll(task1, task2);

            Assert.Equal(2, jobIds.Length);
            Assert.True(jobIds[0] > 0);
            Assert.True(jobIds[1] > 0);

            await CleanupIterationDataAsync(req1);
            await CleanupIterationDataAsync(req2);
        }
    }

    /// <summary>
    /// Requirement (6): Mixed concurrency stress test run 200 times: zero unhandled deadlocks.
    /// A combination of concurrent accepts, counters, double-bookings, and withdrawals.
    /// </summary>
    [Fact]
    public async Task Concurrency6_MixedStressTest_NoUnhandledDeadlocks_Repeated200Times()
    {
        const int iterations = 200;

        for (int iter = 0; iter < iterations; iter++)
        {
            int reqA = await CreateTestRequestAsync(Customer1Id, _provider1ServiceId);
            int reqB = await CreateTestRequestAsync(Customer2Id, _provider1ServiceId);
            int reqC = await CreateTestRequestAsync(Customer1Id, _provider2ServiceId);

            DateTime baseTime = DateTime.UtcNow.Date.AddDays(35 + (iter % 30)).AddHours(8 + (iter % 8));
            int offerA = await CreateTestOfferAsync(reqA, Provider1Id, 1500m, baseTime, baseTime.AddHours(2));
            int offerB = await CreateTestOfferAsync(reqB, Provider1Id, 1800m, baseTime.AddMinutes(30), baseTime.AddHours(2).AddMinutes(30)); // overlaps with A
            int offerC = await CreateTestOfferAsync(reqC, Provider2Id, 2200m, baseTime, baseTime.AddHours(2));

            // Concurrently perform:
            // 1. Accept offer A
            // 2. Counter offer A (race with accept)
            // 3. Accept offer B (race with A for Provider1 schedule)
            // 4. Accept offer C (Provider2, independent)
            var tasks = new List<Task>
            {
                Task.Run(async () =>
                {
                    try { await _repo.AcceptOfferAsync(offerA, Customer1Id); }
                    catch (Exception ex) when (ex is ConcurrencyConflictException or DoubleBookingException or IllegalTransitionException or InvalidOperationException) { }
                }),
                Task.Run(async () =>
                {
                    try
                    {
                        await _repo.CounterOfferAsync(new CounterOfferCommand(
                            ParentOfferId: offerA,
                            OfferedByUserId: Customer1Id,
                            PriceAmount: 1400m,
                            ProposedStartUtc: baseTime.AddHours(1),
                            ProposedEndUtc: baseTime.AddHours(3),
                            ScopeDescription: "Counter"
                        ));
                    }
                    catch (Exception ex) when (ex is ConcurrencyConflictException or IllegalTransitionException or InvalidOperationException) { }
                }),
                Task.Run(async () =>
                {
                    try { await _repo.AcceptOfferAsync(offerB, Customer2Id); }
                    catch (Exception ex) when (ex is DoubleBookingException or ConcurrencyConflictException or IllegalTransitionException) { }
                }),
                Task.Run(async () =>
                {
                    try { await _repo.AcceptOfferAsync(offerC, Customer1Id); }
                    catch (Exception ex) when (ex is ConcurrencyConflictException or DoubleBookingException or IllegalTransitionException) { }
                })
            };

            // None of these should throw unhandled SqlException (specifically deadlock 1205)
            await Task.WhenAll(tasks);

            await CleanupIterationDataAsync(reqA);
            await CleanupIterationDataAsync(reqB);
            await CleanupIterationDataAsync(reqC);
        }
    }

    private async Task<int> CreateTestRequestAsync(int customerId, int serviceId)
    {
        return await _repo.CreateRequestAsync(new CreateRequestCommand(
            CustomerUserId: customerId,
            ProviderServiceId: serviceId,
            Description: "Concurrency test request",
            LocationLabel: "Gulberg III",
            AddressText: null,
            Latitude: 31.5204,
            Longitude: 74.3587,
            LocationSource: "GPS",
            ScheduledStartUtc: null,
            ScheduledEndUtc: null,
            BudgetMin: null,
            BudgetMax: null
        ));
    }

    private async Task<int> CreateTestOfferAsync(int requestId, int providerId, decimal price, DateTime start, DateTime end)
    {
        return await _repo.CreateOfferAsync(new CreateOfferCommand(
            RequestId: requestId,
            OfferedByUserId: providerId,
            PriceAmount: price,
            ProposedStartUtc: start,
            ProposedEndUtc: end,
            ScopeDescription: "Concurrency test offer"
        ));
    }

    private async Task CleanupIterationDataAsync(int requestId)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        const string sql = @"
            ALTER TABLE JobStatusHistory DISABLE TRIGGER TR_JobStatusHistory_AppendOnly;
            DELETE FROM JobStatusHistory WHERE job_id IN (SELECT job_id FROM Jobs WHERE request_id = @RequestId);
            ALTER TABLE JobStatusHistory ENABLE TRIGGER TR_JobStatusHistory_AppendOnly;

            DELETE FROM Jobs WHERE request_id = @RequestId;
            DELETE FROM RequestOffers WHERE request_id = @RequestId AND parent_offer_id IS NOT NULL;
            DELETE FROM RequestOffers WHERE request_id = @RequestId;
            DELETE FROM ServiceRequests WHERE request_id = @RequestId;
        ";

        await conn.ExecuteAsync(sql, new { RequestId = requestId });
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
                (@C1, 'ccust778001', 'CCUST778001', 'ccust778001@test.availync', 'CCUST778001@TEST.AVAILYNC', 1, 
                 'hash', 's1', 'c1', 0, 0, 0, 0, 'Concurrent Customer 1', 1, SYSUTCDATETIME()),
                (@C2, 'ccust778002', 'CCUST778002', 'ccust778002@test.availync', 'CCUST778002@TEST.AVAILYNC', 1, 
                 'hash', 's2', 'c2', 0, 0, 0, 0, 'Concurrent Customer 2', 1, SYSUTCDATETIME()),
                (@P1, 'cprov778003', 'CPROV778003', 'cprov778003@test.availync', 'CPROV778003@TEST.AVAILYNC', 1, 
                 'hash', 's3', 'c3', 0, 0, 0, 0, 'Concurrent Provider 1', 1, SYSUTCDATETIME()),
                (@P2, 'cprov778004', 'CPROV778004', 'cprov778004@test.availync', 'CPROV778004@TEST.AVAILYNC', 1, 
                 'hash', 's4', 'c4', 0, 0, 0, 0, 'Concurrent Provider 2', 1, SYSUTCDATETIME());
            SET IDENTITY_INSERT AspNetUsers OFF;

            INSERT INTO ProviderProfiles (user_id, bio, area_id, address_text, latitude, longitude, service_radius_km, claimed_experience_years, profile_status)
            VALUES 
                (@P1, 'Provider 1 Bio', 1, 'Gulberg', 31.5204, 74.3587, 15.0, 5, 'Active'),
                (@P2, 'Provider 2 Bio', 1, 'Gulberg', 31.5204, 74.3587, 15.0, 5, 'Active');

            INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
            SELECT providers.ProviderId, days.DayOfWeek, 0, 1440
            FROM (VALUES (@P1), (@P2)) AS providers(ProviderId)
            CROSS JOIN (VALUES (0),(1),(2),(3),(4),(5),(6)) AS days(DayOfWeek);

            INSERT INTO ProviderServices (provider_user_id, category_id, title, description, price_model, price_amount, is_active)
            VALUES 
                (@P1, 1, 'Electrician P1', 'Electrical repairs', 'Fixed', 2000.00, 1);
            SELECT SCOPE_IDENTITY();
        ";

        using var multi = await conn.QueryMultipleAsync(sql, new
        {
            C1 = Customer1Id,
            C2 = Customer2Id,
            P1 = Provider1Id,
            P2 = Provider2Id
        });

        _provider1ServiceId = await multi.ReadSingleAsync<int>();

        const string sqlP2 = @"
            INSERT INTO ProviderServices (provider_user_id, category_id, title, description, price_model, price_amount, is_active)
            VALUES (@P2, 1, 'Electrician P2', 'Electrical repairs', 'Fixed', 2500.00, 1);
            SELECT SCOPE_IDENTITY();
        ";
        _provider2ServiceId = await conn.ExecuteScalarAsync<int>(sqlP2, new { P2 = Provider2Id });
    }

    private async Task CleanupAllTestDataAsync()
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();

        const string sql = @"
            ALTER TABLE JobStatusHistory DISABLE TRIGGER TR_JobStatusHistory_AppendOnly;
            DELETE FROM JobStatusHistory WHERE changed_by_user_id IN (@C1, @C2, @P1, @P2);
            DELETE FROM JobStatusHistory WHERE job_id IN (SELECT job_id FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@C1, @C2, @P1, @P2)));
            ALTER TABLE JobStatusHistory ENABLE TRIGGER TR_JobStatusHistory_AppendOnly;

            DELETE FROM Jobs WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@C1, @C2, @P1, @P2));
            DELETE FROM RequestOffers WHERE parent_offer_id IS NOT NULL AND request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@C1, @C2, @P1, @P2));
            DELETE FROM RequestOffers WHERE request_id IN (SELECT request_id FROM ServiceRequests WHERE customer_user_id IN (@C1, @C2, @P1, @P2));
            DELETE FROM ServiceRequests WHERE customer_user_id IN (@C1, @C2, @P1, @P2);

            DELETE FROM ProviderServices WHERE provider_user_id IN (@P1, @P2);
            DELETE FROM ProviderProfiles WHERE user_id IN (@P1, @P2);
            DELETE FROM AspNetUsers WHERE Id IN (@C1, @C2, @P1, @P2);
        ";

        await conn.ExecuteAsync(sql, new
        {
            C1 = Customer1Id,
            C2 = Customer2Id,
            P1 = Provider1Id,
            P2 = Provider2Id
        });
    }
}
