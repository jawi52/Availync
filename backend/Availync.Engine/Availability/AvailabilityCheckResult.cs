using Availync.Core.Contracts;
using Availync.Core.Models;

namespace Availync.Engine.Availability;

public sealed record AvailabilityCheckResult(bool IsAvailable, string? RejectionReason)
{
    public static AvailabilityCheckResult Available { get; } = new(true, null);

    public static AvailabilityCheckResult Rejected(string reason) =>
        new(false, reason ?? throw new ArgumentNullException(nameof(reason)));
}

public sealed record AvailabilityToleranceResult(
    bool IsExactMatch,
    bool IsNearMiss,
    int? OffsetMinutes,
    DateTime? SuggestedStartUtc,
    DateTime? SuggestedEndUtc,
    string? Reason,
    string? RejectionReason)
{
    public bool IsUsable => IsExactMatch || IsNearMiss;

    public static AvailabilityToleranceResult ExactMatch { get; } =
        new(true, false, 0, null, null, null, null);

    public static AvailabilityToleranceResult NearMiss(
        int offsetMinutes,
        DateTime suggestedStartUtc,
        DateTime suggestedEndUtc,
        string reason) =>
        new(false, true, offsetMinutes, suggestedStartUtc, suggestedEndUtc, reason, null);

    public static AvailabilityToleranceResult Unavailable(string rejectionReason) =>
        new(false, false, null, null, null, null,
            rejectionReason ?? throw new ArgumentNullException(nameof(rejectionReason)));
}

public interface ITolerantAvailabilityChecker : IAvailabilityChecker
{
    AvailabilityToleranceResult CheckAvailabilityWithTolerance(
        Provider provider,
        DateTime requestedStartUtc,
        DateTime requestedEndUtc,
        int toleranceMinutes,
        int stepMinutes = 15);
}
