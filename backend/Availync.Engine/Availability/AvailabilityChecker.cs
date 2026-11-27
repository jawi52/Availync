using Availync.Core.Contracts;
using Availync.Core.Models;

namespace Availync.Engine.Availability;

/// <summary>
/// Evaluates provider availability using recurring Pakistan-local weekly rules, UTC exceptions,
/// and UTC busy-job intervals. All intervals use half-open semantics [start, end).
/// </summary>
/// <remarks>
/// Weekly rules are interpreted in fixed Pakistan Standard Time (UTC+05:00), which has no
/// daylight-saving transitions. No machine-local time-zone settings are consulted.
/// </remarks>
public sealed class AvailabilityChecker : IAvailabilityChecker
{
    private static readonly TimeSpan PakistanUtcOffset = TimeSpan.FromHours(5);

    /// <summary>
    /// Implements the shared contract. Detailed rejection information is available through
    /// <see cref="CheckAvailability"/>.
    /// </summary>
    public bool IsAvailable(Provider provider, DateTime requestedStartUtc, DateTime requestedEndUtc) =>
        CheckAvailability(provider, requestedStartUtc, requestedEndUtc).IsAvailable;

    /// <summary>
    /// Checks whether the complete requested UTC interval is covered by effective availability
    /// and does not overlap a booked job.
    /// </summary>
    public AvailabilityCheckResult CheckAvailability(
        Provider provider,
        DateTime requestedStartUtc,
        DateTime requestedEndUtc)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(provider.WeeklyRules);
        ArgumentNullException.ThrowIfNull(provider.Exceptions);
        ArgumentNullException.ThrowIfNull(provider.BookedJobs);

        var request = CreateUtcInterval(
            requestedStartUtc, requestedEndUtc, nameof(requestedStartUtc), nameof(requestedEndUtc));

        var weeklyAndExtra = BuildPositiveAvailability(provider, request);
        var blocked = BuildBlockedIntervals(provider, request);
        var effective = SubtractIntervals(weeklyAndExtra, blocked);

        if (!IsFullyCovered(request, effective))
        {
            return AvailabilityCheckResult.Rejected(
                HasBlockedAvailabilityOverlap(weeklyAndExtra, blocked)
                    ? "blocked by exception"
                    : "outside weekly hours");
        }

        var booked = BuildBookedIntervals(provider);
        if (booked.Any(interval => interval.Overlaps(request)))
            return AvailabilityCheckResult.Rejected("already booked");

        return AvailabilityCheckResult.Available;
    }

    /// <summary>
    /// Returns the effective rule-based availability windows intersecting a UTC range.
    /// This is the same weekly/exception union-minus-block calculation used by CheckAvailability;
    /// booked jobs are intentionally excluded because this method previews the provider's schedule,
    /// while CheckAvailability additionally rejects intervals that overlap bookings.
    /// </summary>
    public IReadOnlyList<TimeInterval> GetEffectiveAvailabilityIntervals(
        Provider provider, DateTime fromUtc, DateTime toUtc)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(provider.WeeklyRules);
        ArgumentNullException.ThrowIfNull(provider.Exceptions);
        ArgumentNullException.ThrowIfNull(provider.BookedJobs);
        var request = CreateUtcInterval(fromUtc, toUtc, nameof(fromUtc), nameof(toUtc));
        var positive = BuildPositiveAvailability(provider, request);
        var blocked = BuildBlockedIntervals(provider, request);
        return SubtractIntervals(positive, blocked).AsReadOnly();
    }

    private static List<TimeInterval> BuildPositiveAvailability(Provider provider, TimeInterval request)
    {
        var intervals = new List<TimeInterval>();
        foreach (var rule in provider.WeeklyRules)
            ValidateWeeklyRule(rule);

        // Convert UTC bounds into Pakistan wall-clock values. DateTime ticks are retained;
        // Kind is deliberately not used as a time-zone conversion because PKT is fixed at UTC+5.
        var localStart = request.Start.Add(PakistanUtcOffset);
        var localEnd = request.End.Add(PakistanUtcOffset);

        // An end exactly at local midnight belongs to the preceding day for interval expansion.
        var finalLocalDate = localEnd.TimeOfDay == TimeSpan.Zero
            ? localEnd.Date.AddDays(-1)
            : localEnd.Date;

        for (var localDate = localStart.Date; localDate <= finalLocalDate; localDate = localDate.AddDays(1))
        {
            var day = (int)localDate.DayOfWeek; // .NET Sunday = 0, matching the contract.
            foreach (var rule in provider.WeeklyRules)
            {
                if (rule.DayOfWeek != day)
                    continue;

                var localRuleStart = localDate.AddMinutes(rule.StartMinute);
                var localRuleEnd = localDate.AddMinutes(rule.EndMinute);
                var utcRuleStart = localRuleStart.Subtract(PakistanUtcOffset);
                var utcRuleEnd = localRuleEnd.Subtract(PakistanUtcOffset);
                AddIntersection(intervals, request, new TimeInterval(utcRuleStart, utcRuleEnd));
            }
        }

        foreach (var exception in provider.Exceptions)
        {
            ArgumentNullException.ThrowIfNull(exception);
            var exceptionInterval = CreateUtcInterval(
                exception.StartsAtUtc, exception.EndsAtUtc,
                nameof(exception.StartsAtUtc), nameof(exception.EndsAtUtc));

            if (exception.IsAvailable)
                AddIntersection(intervals, request, exceptionInterval);
        }

        return MergeIntervals(intervals);
    }

    private static List<TimeInterval> BuildBlockedIntervals(Provider provider, TimeInterval request)
    {
        var intervals = new List<TimeInterval>();
        foreach (var exception in provider.Exceptions)
        {
            ArgumentNullException.ThrowIfNull(exception);
            if (exception.IsAvailable)
                continue;

            var blockedInterval = CreateUtcInterval(
                exception.StartsAtUtc, exception.EndsAtUtc,
                nameof(exception.StartsAtUtc), nameof(exception.EndsAtUtc));
            AddIntersection(intervals, request, blockedInterval);
        }

        return MergeIntervals(intervals);
    }

    private static List<TimeInterval> BuildBookedIntervals(Provider provider)
    {
        var intervals = new List<TimeInterval>(provider.BookedJobs.Count);
        foreach (var booked in provider.BookedJobs)
        {
            ArgumentNullException.ThrowIfNull(booked);
            intervals.Add(CreateUtcInterval(booked.Start, booked.End, nameof(booked.Start), nameof(booked.End)));
        }

        return MergeIntervals(intervals);
    }

    private static void ValidateWeeklyRule(WeeklyAvailabilityRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.DayOfWeek is < 0 or > 6)
            throw new ArgumentOutOfRangeException(nameof(rule.DayOfWeek), "DayOfWeek must be 0 (Sunday) through 6 (Saturday).");
        if (rule.StartMinute is < 0 or > 1439)
            throw new ArgumentOutOfRangeException(nameof(rule.StartMinute), "StartMinute must be between 0 and 1439.");
        if (rule.EndMinute is < 1 or > 1440 || rule.StartMinute >= rule.EndMinute)
            throw new ArgumentOutOfRangeException(nameof(rule.EndMinute),
                "EndMinute must be greater than StartMinute and no greater than 1440. Overnight rules are not supported.");
    }

    private static TimeInterval CreateUtcInterval(
        DateTime start,
        DateTime end,
        string startParameterName,
        string endParameterName)
    {
        // Unspecified values are treated as UTC because the model and method contracts explicitly
        // define these fields as UTC and database providers commonly materialize them as Unspecified.
        // Local values are rejected: silently converting them would depend on the host machine zone.
        if (start.Kind == DateTimeKind.Local)
            throw new ArgumentException("Local DateTime values are not accepted; supply UTC or Unspecified UTC values.", startParameterName);
        if (end.Kind == DateTimeKind.Local)
            throw new ArgumentException("Local DateTime values are not accepted; supply UTC or Unspecified UTC values.", endParameterName);

        var utcStart = DateTime.SpecifyKind(start, DateTimeKind.Utc);
        var utcEnd = DateTime.SpecifyKind(end, DateTimeKind.Utc);
        if (utcStart >= utcEnd)
            throw new ArgumentException("Interval start must be earlier than interval end.", startParameterName);

        return new TimeInterval(utcStart, utcEnd);
    }

    private static void AddIntersection(List<TimeInterval> target, TimeInterval outer, TimeInterval candidate)
    {
        var start = candidate.Start > outer.Start ? candidate.Start : outer.Start;
        var end = candidate.End < outer.End ? candidate.End : outer.End;
        if (start < end)
            target.Add(new TimeInterval(start, end));
    }

    /// <summary>Sorts and merges overlapping or adjacent intervals into disjoint intervals.</summary>
    private static List<TimeInterval> MergeIntervals(List<TimeInterval> intervals)
    {
        if (intervals.Count <= 1)
            return intervals;

        intervals.Sort(static (left, right) =>
        {
            var byStart = left.Start.CompareTo(right.Start);
            return byStart != 0 ? byStart : left.End.CompareTo(right.End);
        });

        var merged = new List<TimeInterval>(intervals.Count);
        var currentStart = intervals[0].Start;
        var currentEnd = intervals[0].End;

        for (var i = 1; i < intervals.Count; i++)
        {
            var next = intervals[i];
            if (next.Start <= currentEnd)
            {
                if (next.End > currentEnd)
                    currentEnd = next.End;
                continue;
            }

            merged.Add(new TimeInterval(currentStart, currentEnd));
            currentStart = next.Start;
            currentEnd = next.End;
        }

        merged.Add(new TimeInterval(currentStart, currentEnd));
        return merged;
    }

    /// <summary>Subtracts sorted blocked intervals from sorted positive availability intervals.</summary>
    private static List<TimeInterval> SubtractIntervals(
        List<TimeInterval> available,
        List<TimeInterval> blocked)
    {
        if (available.Count == 0 || blocked.Count == 0)
            return available;

        var result = new List<TimeInterval>();
        var blockIndex = 0;

        foreach (var window in available)
        {
            var cursor = window.Start;
            while (blockIndex < blocked.Count && blocked[blockIndex].End <= cursor)
                blockIndex++;

            var scanIndex = blockIndex;
            while (scanIndex < blocked.Count && blocked[scanIndex].Start < window.End)
            {
                var block = blocked[scanIndex];

                if (block.Start > cursor)
                    result.Add(new TimeInterval(cursor, block.Start < window.End ? block.Start : window.End));

                if (block.End > cursor)
                    cursor = block.End;

                // Retain a block that extends past this window; it can overlap a later window.
                if (block.End > window.End)
                    break;

                scanIndex++;
                if (cursor >= window.End)
                    break;
            }

            if (cursor < window.End)
                result.Add(new TimeInterval(cursor, window.End));

            blockIndex = scanIndex;
            while (blockIndex < blocked.Count && blocked[blockIndex].End <= window.End)
                blockIndex++;
        }

        return result;
    }

    private static bool HasBlockedAvailabilityOverlap(
        List<TimeInterval> positiveAvailability,
        List<TimeInterval> blocked)
    {
        var availableIndex = 0;
        var blockedIndex = 0;

        while (availableIndex < positiveAvailability.Count && blockedIndex < blocked.Count)
        {
            var available = positiveAvailability[availableIndex];
            var block = blocked[blockedIndex];

            if (available.Overlaps(block))
                return true;

            if (available.End <= block.Start)
                availableIndex++;
            else
                blockedIndex++;
        }

        return false;
    }

    private static bool IsFullyCovered(TimeInterval request, List<TimeInterval> effective)
    {
        // Effective intervals are sorted and disjoint. A single interval must contain the request:
        // any actual gap makes the complete requested duration unavailable.
        foreach (var interval in effective)
        {
            if (interval.Start > request.Start)
                return false;
            if (interval.Start <= request.Start && interval.End >= request.End)
                return true;
            if (interval.End > request.Start)
                return false;
        }

        return false;
    }
}
