using Availync.Core.Models;
using Availync.Data.Marketplace.StateMachines;

namespace Availync.Data.Marketplace;

public class MarketplaceException : Exception
{
    public MarketplaceException(string message) : base(message) { }
    public MarketplaceException(string message, Exception inner) : base(message, inner) { }
}

public class DoubleBookingException : MarketplaceException
{
    public DoubleBookingException(string message) : base(message) { }
}

public class ConcurrencyConflictException : MarketplaceException
{
    public ConcurrencyConflictException(string message) : base(message) { }
    public ConcurrencyConflictException(string message, Exception inner) : base(message, inner) { }
}

public record CreateRequestCommand(
    int CustomerUserId,
    int ProviderServiceId,
    string Description,
    string? LocationLabel,
    string? AddressText,
    double Latitude,
    double Longitude,
    string LocationSource, // 'GPS' or 'Area'
    DateTime? ScheduledStartUtc,
    DateTime? ScheduledEndUtc,
    decimal? BudgetMin,
    decimal? BudgetMax
);

public record CreateOfferCommand(
    int RequestId,
    int OfferedByUserId,
    decimal PriceAmount,
    DateTime ProposedStartUtc,
    DateTime ProposedEndUtc,
    string ScopeDescription
);

public record CounterOfferCommand(
    int ParentOfferId,
    int OfferedByUserId,
    decimal PriceAmount,
    DateTime ProposedStartUtc,
    DateTime ProposedEndUtc,
    string ScopeDescription
);

public record RequestSummaryDto(
    int RequestId,
    int CustomerUserId,
    string CustomerName,
    int ProviderServiceId,
    int ProviderUserId,
    string ProviderName,
    int CategoryId,
    string CategoryName,
    string Description,
    string? LocationLabel,
    double Latitude,
    double Longitude,
    DateTime? ScheduledStartUtc,
    DateTime? ScheduledEndUtc,
    decimal? BudgetMin,
    decimal? BudgetMax,
    RequestStatus Status,
    DateTime CreatedAtUtc,
    int? ActiveOfferId,
    OfferStatus? ActiveOfferStatus,
    decimal? ActiveOfferPrice,
    int? JobId,
    JobStatus? JobStatus
);

public record OfferDto(
    int OfferId,
    int RequestId,
    int OfferedByUserId,
    string OfferedByName,
    int? ParentOfferId,
    decimal PriceAmount,
    DateTime ProposedStartUtc,
    DateTime ProposedEndUtc,
    string ScopeDescription,
    OfferStatus Status,
    int? ResolvedByUserId,
    DateTime? ResolvedAtUtc,
    DateTime CreatedAtUtc
);

public record JobHistoryDto(
    int HistoryId,
    int JobId,
    string? FromStatus,
    string ToStatus,
    int ChangedByUserId,
    string ChangedByName,
    DateTime ChangedAtUtc,
    string? Note
);

public record JobDto(
    int JobId,
    int RequestId,
    int AcceptedOfferId,
    JobStatus Status,
    DateTime CreatedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc,
    DateTime? CancelledAtUtc,
    int? CancelledByUserId,
    string? CancellationReason,
    List<JobHistoryDto> History
);

public record RequestDetailDto(
    RequestSummaryDto Request,
    List<OfferDto> Offers,
    JobDto? Job
);

public record PagedResult<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize
);
