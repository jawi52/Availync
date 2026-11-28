using Availync.Core.Models;

namespace Availync.Data.Marketplace;

public interface IMarketplaceRepository
{
    // Requests
    Task<int> CreateRequestAsync(CreateRequestCommand command, CancellationToken ct = default);
    Task<PagedResult<RequestSummaryDto>> GetCustomerRequestsAsync(int customerUserId, int page = 1, int pageSize = 20, CancellationToken ct = default);
    Task<PagedResult<RequestSummaryDto>> GetProviderInboxAsync(int providerUserId, int page = 1, int pageSize = 20, CancellationToken ct = default);
    Task<PagedResult<JobListItemDto>> GetMyJobsAsync(int userId, JobStatus? status = null, int page = 1, int pageSize = 20, CancellationToken ct = default);
    Task<ProviderDashboardStatsDto> GetProviderDashboardAsync(int providerUserId, CancellationToken ct = default);
    Task<CustomerDashboardStatsDto> GetCustomerDashboardAsync(int customerUserId, CancellationToken ct = default);
    Task<AdminDashboardStatsDto> GetAdminDashboardAsync(CancellationToken ct = default);
    Task<RequestDetailDto?> GetRequestDetailsAsync(int requestId, int requestingUserId, CancellationToken ct = default);
    Task CancelRequestAsync(int requestId, int actingUserId, CancellationToken ct = default);

    // Offers & Negotiation
    Task<int> CreateOfferAsync(CreateOfferCommand command, CancellationToken ct = default);
    Task<int> CounterOfferAsync(CounterOfferCommand command, CancellationToken ct = default);
    Task RejectOfferAsync(int offerId, int actingUserId, CancellationToken ct = default);
    Task WithdrawOfferAsync(int offerId, int actingUserId, CancellationToken ct = default);
    
    // Concurrency-critical offer acceptance & job booking
    Task<int> AcceptOfferAsync(int offerId, int actingUserId, CancellationToken ct = default);

    // Job Lifecycle
    Task StartJobAsync(int jobId, int providerUserId, CancellationToken ct = default);
    Task CompleteJobAsync(int jobId, int providerUserId, CancellationToken ct = default);
    Task CancelJobAsync(int jobId, int actingUserId, string reason, CancellationToken ct = default);
}
