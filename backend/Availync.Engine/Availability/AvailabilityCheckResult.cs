namespace Availync.Engine.Availability;

public sealed record AvailabilityCheckResult(bool IsAvailable, string? RejectionReason)
{
    public static AvailabilityCheckResult Available { get; } = new(true, null);

    public static AvailabilityCheckResult Rejected(string reason) =>
        new(false, reason ?? throw new ArgumentNullException(nameof(reason)));
}
