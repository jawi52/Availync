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
    string LocationSource,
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
    JobStatus? JobStatus,
    int? ConversationId = null,
    string? ConversationStatus = null,
    int? ActiveInspectionId = null,
    InspectionStatus? ActiveInspectionStatus = null,
    int? CompletedInspectionId = null,
    decimal? CompletedInspectionFee = null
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
    DateTime CreatedAtUtc,
    int? SourceInspectionId = null,
    bool CreditInspectionFee = false,
    decimal InspectionCreditAmount = 0m,
    decimal? OriginalServicePrice = null
);

public record CreateInspectionCommand(
    int RequestId,
    int ProviderUserId,
    decimal FeeAmount,
    DateTime ProposedStartUtc,
    DateTime ProposedEndUtc,
    string ScopeDescription
);

public record CreateFinalOfferFromInspectionCommand(
    int InspectionId,
    int ProviderUserId,
    decimal OriginalServicePrice,
    bool CreditInspectionFee,
    DateTime ProposedStartUtc,
    DateTime ProposedEndUtc,
    string ScopeDescription
);

public record InspectionHistoryDto(
    int HistoryId,
    int InspectionId,
    string? FromStatus,
    string ToStatus,
    int ChangedByUserId,
    string ChangedByName,
    DateTime ChangedAtUtc,
    string? Note
);

public record InspectionDto(
    int InspectionId,
    int RequestId,
    int ProviderUserId,
    string ProviderName,
    int CustomerUserId,
    string CustomerName,
    decimal FeeAmount,
    DateTime ProposedStartUtc,
    DateTime ProposedEndUtc,
    string ScopeDescription,
    InspectionStatus Status,
    DateTime CreatedAtUtc,
    DateTime? AcceptedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc,
    DateTime? RejectedAtUtc,
    DateTime? CancelledAtUtc,
    int? CancelledByUserId,
    string? CancellationReason,
    List<InspectionHistoryDto> History,
    int? ConversationId = null,
    string? ConversationStatus = null,
    bool HasLiveFinalOffer = false,
    string RequestStatus = "",
    int? JobId = null,
    string? JobStatus = null,
    bool CanSendFinalOffer = false
);

public sealed record InspectionListItemDto(
    int InspectionId,
    int RequestId,
    string Description,
    string CategoryName,
    string ServiceTitle,
    int CustomerUserId,
    string CustomerName,
    int ProviderUserId,
    string ProviderName,
    InspectionStatus Status,
    decimal FeeAmount,
    DateTime ProposedStartUtc,
    DateTime ProposedEndUtc,
    string ScopeDescription,
    DateTime CreatedAtUtc,
    DateTime? AcceptedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc,
    DateTime? RejectedAtUtc,
    DateTime? CancelledAtUtc,
    string? CancellationReason,
    int? ConversationId = null,
    string? ConversationStatus = null,
    bool HasLiveFinalOffer = false,
    string RequestStatus = "",
    int? JobId = null,
    string? JobStatus = null,
    bool CanSendFinalOffer = false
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
    List<JobHistoryDto> History,
    int? ConversationId = null,
    string? ConversationStatus = null
);

public record RequestDetailDto(
    RequestSummaryDto Request,
    List<OfferDto> Offers,
    JobDto? Job,
    List<InspectionDto>? Inspections = null
);

public record PagedResult<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize
);

public sealed record JobListItemDto(
    int JobId,
    int RequestId,
    string Description,
    string CategoryName,
    string ServiceTitle,
    int CustomerUserId,
    string CustomerName,
    int ProviderUserId,
    string ProviderName,
    JobStatus Status,
    decimal AgreedPrice,
    DateTime AgreedStartUtc,
    DateTime AgreedEndUtc,
    DateTime CreatedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc,
    DateTime? CancelledAtUtc,
    string? CancellationReason,
    int? ConversationId = null,
    string? ConversationStatus = null,
    bool HasReview = false);

public sealed class ProviderDashboardStatsDto
{
    public int TotalIncomingRequests { get; set; }
    public int OpenRequests { get; set; }
    public int NegotiatingRequests { get; set; }
    public int TotalJobs { get; set; }
    public int AcceptedJobs { get; set; }
    public int InProgressJobs { get; set; }
    public int CompletedJobs { get; set; }
    public int CancelledJobs { get; set; }
    public decimal CompletedJobValuePkr { get; set; }
    public decimal CompletedJobValueLast30DaysPkr { get; set; }
    public decimal ActiveJobValuePkr { get; set; }
    public int TotalInspections { get; set; }
    public int PendingInspections { get; set; }
    public int AcceptedInspections { get; set; }
    public int InProgressInspections { get; set; }
    public int CompletedInspections { get; set; }
    public int CancelledInspections { get; set; }
    public int RejectedInspections { get; set; }
    public decimal CompletedInspectionValuePkr { get; set; }
    public decimal CompletedInspectionValueLast30DaysPkr { get; set; }
    public decimal ActiveInspectionValuePkr { get; set; }
    public decimal TotalEarningsPkr { get; set; }
    public decimal TotalEarningsLast30DaysPkr { get; set; }
}

public sealed class CustomerDashboardStatsDto
{
    public int TotalRequests { get; set; }
    public int OpenRequests { get; set; }
    public int NegotiatingRequests { get; set; }
    public int AcceptedRequests { get; set; }
    public int CancelledRequests { get; set; }
    public int TotalJobs { get; set; }
    public int AcceptedJobs { get; set; }
    public int InProgressJobs { get; set; }
    public int CompletedJobs { get; set; }
    public int CancelledJobs { get; set; }
    public int TotalInspections { get; set; }
    public int PendingInspections { get; set; }
    public int AcceptedInspections { get; set; }
    public int InProgressInspections { get; set; }
    public int CompletedInspections { get; set; }
    public int CancelledInspections { get; set; }
    public int RejectedInspections { get; set; }
    public decimal CompletedJobSpendPkr { get; set; }
    public decimal CompletedInspectionSpendPkr { get; set; }
    public decimal TotalSpentPkr { get; set; }
    public decimal SpentLast30DaysPkr { get; set; }
    public decimal ActiveCommittedSpendPkr { get; set; }
}

public sealed class AdminDashboardStatsDto
{
    public int TotalUsers { get; set; }
    public int ActiveUsers { get; set; }
    public int ActiveProviders { get; set; }
    public int TotalRequests { get; set; }
    public int OpenRequests { get; set; }
    public int NegotiatingRequests { get; set; }
    public int TotalJobs { get; set; }
    public int CompletedJobs { get; set; }
    public int HiddenReviews { get; set; }
}
