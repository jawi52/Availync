namespace Availync.Data.Availability;

public sealed record WeeklyRuleDto(int DayOfWeek, int StartMinute, int EndMinute);

public sealed record AvailabilityExceptionDto(
    int ExceptionId,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsAvailable,
    string? Reason);

public sealed record BookedJobIntervalDto(DateTime StartsAtUtc, DateTime EndsAtUtc);

public sealed record ProviderAvailabilityDto(
    IReadOnlyList<WeeklyRuleDto> WeeklyRules,
    IReadOnlyList<AvailabilityExceptionDto> Exceptions,
    IReadOnlyList<BookedJobIntervalDto>? BookedJobs = null);

public sealed record CreateAvailabilityExceptionCommand(
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsAvailable,
    string? Reason);

public sealed record EffectiveAvailabilityIntervalDto(DateTime StartsAtUtc, DateTime EndsAtUtc);

// Declares DTOs for weekly rules, exceptions, booked job intervals, and effective availability windows.
