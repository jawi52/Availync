using Availync.Data;
using Availync.Data.Marketplace;
using Availync.Data.Reviews;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Availync.Tests.Reviews;

[Collection("DatabaseIntegrationTests")]
[Trait("Category", "DatabaseIntegration")]
public class ReviewsRepositoryIntegrationTests : IAsyncLifetime
{
    private readonly string _connectionString;
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly MarketplaceRepository _marketplaceRepository;
    private readonly ReviewsRepository _reviewsRepository;

    private const int CustomerId = 778101;
    private const int ProviderId = 778102;
    private const int OtherUserId = 778103;

    private int _providerServiceId;

    public ReviewsRepositoryIntegrationTests()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<ReviewsRepositoryIntegrationTests>()
            .Build();

        _connectionString =
            config.GetConnectionString("TestDatabase")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True";

        _connectionFactory = new SqlConnectionFactory(_connectionString);

        _marketplaceRepository =
            new MarketplaceRepository(_connectionFactory);

        _reviewsRepository =
            new ReviewsRepository(_connectionFactory);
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
    public async Task CreateReview_CompletedJobByCustomer_Succeeds()
    {
        int jobId = await CreateCompletedJobAsync();

        var result = await _reviewsRepository.CreateAsync(
            new CreateReviewCommand(
                JobId: jobId,
                CustomerUserId: CustomerId,
                Rating: 5,
                Comment: "Excellent service."));

        Assert.True(result.ReviewId > 0);
        Assert.Equal(ProviderId, result.ProviderUserId);
    }

    [Fact]
    public async Task CreateReview_NonCustomerIsRejected()
    {
        int jobId = await CreateCompletedJobAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _reviewsRepository.CreateAsync(
                new CreateReviewCommand(
                    JobId: jobId,
                    CustomerUserId: OtherUserId,
                    Rating: 5,
                    Comment: "Not my job.")));
    }

    [Fact]
    public async Task CreateReview_JobNotCompletedIsRejected()
    {
        int jobId = await CreateAcceptedJobAsync();

        await Assert.ThrowsAsync<ReviewRuleException>(
            () => _reviewsRepository.CreateAsync(
                new CreateReviewCommand(
                    JobId: jobId,
                    CustomerUserId: CustomerId,
                    Rating: 4,
                    Comment: "Job is not completed yet.")));
    }

    [Fact]
    public async Task CreateReview_SecondReviewForSameJobIsRejected()
    {
        int jobId = await CreateCompletedJobAsync();

        var command = new CreateReviewCommand(
            JobId: jobId,
            CustomerUserId: CustomerId,
            Rating: 5,
            Comment: "Good work.");

        await _reviewsRepository.CreateAsync(command);

        await Assert.ThrowsAsync<ReviewAlreadyExistsException>(
            () => _reviewsRepository.CreateAsync(command));
    }

    [Fact]
    public async Task HiddenReview_IsExcludedFromProviderReviewList()
    {
        int jobId = await CreateCompletedJobAsync();

        var created = await _reviewsRepository.CreateAsync(
            new CreateReviewCommand(
                JobId: jobId,
                CustomerUserId: CustomerId,
                Rating: 2,
                Comment: "Test review to hide."));

        var beforeHide =
            await _reviewsRepository.GetProviderReviewsAsync(
                ProviderId,
                page: 1,
                pageSize: 20);

        Assert.Contains(
            beforeHide.Items,
            review => review.ReviewId == created.ReviewId);

        await _reviewsRepository.SetVisibilityAsync(
            created.ReviewId,
            visible: false);

        var afterHide =
            await _reviewsRepository.GetProviderReviewsAsync(
                ProviderId,
                page: 1,
                pageSize: 20);

        Assert.DoesNotContain(
            afterHide.Items,
            review => review.ReviewId == created.ReviewId);
    }

    [Fact]
    public async Task GetAdminReviews_ReturnsVisibleAndHiddenReviewsWithFilters()
    {
        int firstJobId = await CreateCompletedJobAsync();
        int secondJobId = await CreateCompletedJobAsync();

        var visible = await _reviewsRepository.CreateAsync(
            new CreateReviewCommand(
                firstJobId,
                CustomerId,
                5,
                "Visible admin list review."));

        var hidden = await _reviewsRepository.CreateAsync(
            new CreateReviewCommand(
                secondJobId,
                CustomerId,
                2,
                "Hidden admin list review."));

        await _reviewsRepository.SetVisibilityAsync(
            hidden.ReviewId,
            visible: false);

        var all = await _reviewsRepository.GetAdminReviewsAsync(
            page: 1,
            pageSize: 20);

        Assert.Contains(all.Items, item => item.ReviewId == visible.ReviewId);
        Assert.Contains(all.Items, item => item.ReviewId == hidden.ReviewId);

        var hiddenOnly = await _reviewsRepository.GetAdminReviewsAsync(
            visibility: "Hidden",
            search: "Hidden admin list",
            page: 1,
            pageSize: 20);

        var hiddenItem = Assert.Single(hiddenOnly.Items);
        Assert.Equal(hidden.ReviewId, hiddenItem.ReviewId);
        Assert.Equal("Hidden", hiddenItem.Visibility);
        Assert.Equal("Review Test Customer", hiddenItem.CustomerName);
        Assert.Equal("Review Test Provider", hiddenItem.ProviderName);
    }

    [Fact]
    public async Task SetVisibility_ReviewCanBeShownAgain()
    {
        int jobId = await CreateCompletedJobAsync();

        var created = await _reviewsRepository.CreateAsync(
            new CreateReviewCommand(
                JobId: jobId,
                CustomerUserId: CustomerId,
                Rating: 4,
                Comment: "Visibility test."));

        await _reviewsRepository.SetVisibilityAsync(
            created.ReviewId,
            visible: false);

        await _reviewsRepository.SetVisibilityAsync(
            created.ReviewId,
            visible: true);

        var result =
            await _reviewsRepository.GetProviderReviewsAsync(
                ProviderId,
                page: 1,
                pageSize: 20);

        Assert.Contains(
            result.Items,
            review => review.ReviewId == created.ReviewId);
    }

    private async Task<int> CreateAcceptedJobAsync()
    {
        int requestId =
            await _marketplaceRepository.CreateRequestAsync(
                new Availync.Data.Marketplace.CreateRequestCommand(
                    CustomerUserId: CustomerId,
                    ProviderServiceId: _providerServiceId,
                    Description: "Review integration test job",
                    LocationLabel: "Test area",
                    AddressText: "Test address",
                    Latitude: 31.5204,
                    Longitude: 74.3587,
                    LocationSource: "GPS",
                    ScheduledStartUtc: DateTime.UtcNow.AddDays(3),
                    ScheduledEndUtc: DateTime.UtcNow.AddDays(3).AddHours(2),
                    BudgetMin: 1000m,
                    BudgetMax: 3000m));

        var startUtc =
            DateTime.UtcNow.Date.AddDays(5).AddHours(10);

        int offerId =
            await _marketplaceRepository.CreateOfferAsync(
                new CreateOfferCommand(
                    RequestId: requestId,
                    OfferedByUserId: ProviderId,
                    PriceAmount: 2000m,
                    ProposedStartUtc: startUtc,
                    ProposedEndUtc: startUtc.AddHours(2),
                    ScopeDescription: "Review test service"));

        return await _marketplaceRepository.AcceptOfferAsync(
            offerId,
            CustomerId);
    }

    private async Task<int> CreateCompletedJobAsync()
    {
        int jobId = await CreateAcceptedJobAsync();

        await _marketplaceRepository.StartJobAsync(
            jobId,
            ProviderId);

        await _marketplaceRepository.CompleteJobAsync(
            jobId,
            ProviderId);

        return jobId;
    }

    private async Task SeedBaseTestDataAsync()
    {
        await using var connection =
            new SqlConnection(_connectionString);

        await connection.OpenAsync();

        const string insertUsersSql = @"
SET IDENTITY_INSERT AspNetUsers ON;

INSERT INTO AspNetUsers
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
    @CustomerId,
    'reviewcust778101',
    'REVIEWCUST778101',
    'reviewcust778101@test.availync',
    'REVIEWCUST778101@TEST.AVAILYNC',
    1,
    'hash',
    'reviewstamp1',
    'reviewconcurrency1',
    0,
    0,
    0,
    0,
    'Review Test Customer',
    1,
    SYSUTCDATETIME()
),
(
    @ProviderId,
    'reviewprov778102',
    'REVIEWPROV778102',
    'reviewprov778102@test.availync',
    'REVIEWPROV778102@TEST.AVAILYNC',
    1,
    'hash',
    'reviewstamp2',
    'reviewconcurrency2',
    0,
    0,
    0,
    0,
    'Review Test Provider',
    1,
    SYSUTCDATETIME()
),
(
    @OtherUserId,
    'reviewother778103',
    'REVIEWOTHER778103',
    'reviewother778103@test.availync',
    'REVIEWOTHER778103@TEST.AVAILYNC',
    1,
    'hash',
    'reviewstamp3',
    'reviewconcurrency3',
    0,
    0,
    0,
    0,
    'Review Test Other User',
    1,
    SYSUTCDATETIME()
);

SET IDENTITY_INSERT AspNetUsers OFF;
";

        await connection.ExecuteAsync(
            insertUsersSql,
            new
            {
                CustomerId,
                ProviderId,
                OtherUserId
            });

        const string insertProfileSql = @"
INSERT INTO ProviderProfiles
(
    user_id,
    bio,
    area_id,
    address_text,
    latitude,
    longitude,
    service_radius_km,
    claimed_experience_years,
    profile_status
)
VALUES
(
    @ProviderId,
    'Review integration test provider',
    1,
    'Test area',
    31.5204,
    74.3587,
    10.0,
    5,
    'Active'
);
";

        await connection.ExecuteAsync(
            insertProfileSql,
            new { ProviderId });

        await connection.ExecuteAsync(@"
            INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
            SELECT @ProviderId, days.DayOfWeek, 0, 1440
            FROM (VALUES (0),(1),(2),(3),(4),(5),(6)) AS days(DayOfWeek);",
            new { ProviderId });

        const string insertServiceSql = @"
INSERT INTO ProviderServices
(
    provider_user_id,
    category_id,
    title,
    description,
    price_model,
    price_amount,
    is_active
)
VALUES
(
    @ProviderId,
    1,
    'Review Test Service',
    'Service for review integration tests',
    'Fixed',
    2000.00,
    1
);

SELECT CAST(SCOPE_IDENTITY() AS INT);
";

        _providerServiceId =
            await connection.ExecuteScalarAsync<int>(
                insertServiceSql,
                new { ProviderId });
    }

    private async Task CleanupTestDataAsync()
    {
        await using var connection =
            new SqlConnection(_connectionString);

        await connection.OpenAsync();

        const string cleanupSql = @"
DELETE FROM Reviews
WHERE job_id IN
(
    SELECT job_id
    FROM Jobs
    WHERE request_id IN
    (
        SELECT request_id
        FROM ServiceRequests
        WHERE customer_user_id IN
        (
            @CustomerId,
            @ProviderId,
            @OtherUserId
        )
    )
);

ALTER TABLE JobStatusHistory
DISABLE TRIGGER TR_JobStatusHistory_AppendOnly;

DELETE FROM JobStatusHistory
WHERE job_id IN
(
    SELECT job_id
    FROM Jobs
    WHERE request_id IN
    (
        SELECT request_id
        FROM ServiceRequests
        WHERE customer_user_id IN
        (
            @CustomerId,
            @ProviderId,
            @OtherUserId
        )
    )
);

DELETE FROM JobStatusHistory
WHERE changed_by_user_id IN
(
    @CustomerId,
    @ProviderId,
    @OtherUserId
);

ALTER TABLE JobStatusHistory
ENABLE TRIGGER TR_JobStatusHistory_AppendOnly;

DELETE FROM NotificationOutbox
WHERE recipient_user_id IN (@CustomerId, @ProviderId, @OtherUserId);

DELETE FROM Notifications
WHERE recipient_user_id IN (@CustomerId, @ProviderId, @OtherUserId);

DELETE FROM NotificationPreferences
WHERE user_id IN (@CustomerId, @ProviderId, @OtherUserId);

DELETE FROM ConversationReports
WHERE reported_by_user_id IN (@CustomerId, @ProviderId, @OtherUserId)
   OR conversation_id IN (SELECT conversation_id FROM Conversations WHERE customer_user_id IN (@CustomerId, @ProviderId, @OtherUserId) OR provider_user_id IN (@CustomerId, @ProviderId, @OtherUserId));

DELETE FROM Conversations
WHERE customer_user_id IN (@CustomerId, @ProviderId, @OtherUserId)
   OR provider_user_id IN (@CustomerId, @ProviderId, @OtherUserId);

DELETE FROM JobDestinationSnapshots
WHERE request_id IN
(
    SELECT request_id
    FROM ServiceRequests
    WHERE customer_user_id IN (@CustomerId, @ProviderId, @OtherUserId)
);

DELETE FROM Jobs
WHERE request_id IN
(
    SELECT request_id
    FROM ServiceRequests
    WHERE customer_user_id IN
    (
        @CustomerId,
        @ProviderId,
        @OtherUserId
    )
);

DELETE FROM RequestOffers
WHERE offered_by_user_id IN
(
    @CustomerId,
    @ProviderId,
    @OtherUserId
)
OR resolved_by_user_id IN
(
    @CustomerId,
    @ProviderId,
    @OtherUserId
);

DELETE FROM ServiceRequests
WHERE customer_user_id IN
(
    @CustomerId,
    @ProviderId,
    @OtherUserId
);

DELETE FROM ProviderServices
WHERE provider_user_id IN
(
    @CustomerId,
    @ProviderId,
    @OtherUserId
);

DELETE FROM ProviderProfiles
WHERE user_id IN
(
    @CustomerId,
    @ProviderId,
    @OtherUserId
);

DELETE FROM AspNetUsers
WHERE Id IN
(
    @CustomerId,
    @ProviderId,
    @OtherUserId
);
";

        await connection.ExecuteAsync(
            cleanupSql,
            new
            {
                CustomerId,
                ProviderId,
                OtherUserId
            });
    }
}

// Integration-tests review submission, eligibility checks, and moderation against SQL Server LocalDB.
