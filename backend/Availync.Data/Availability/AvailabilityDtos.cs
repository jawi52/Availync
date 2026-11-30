namespace Availync.Data.Availability;

public sealed record WeeklyRuleDto(int DayOfWeek, int StartMinute, int EndMinute);

public sealed record AvailabilityExceptionDto(
    int ExceptionId,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsAvailable,
    string? Reason);

public sealed record ProviderAvailabilityDto(
    IReadOnlyList<WeeklyRuleDto> WeeklyRules,
    IReadOnlyList<AvailabilityExceptionDto> Exceptions);

public sealed record CreateAvailabilityExceptionCommand(
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsAvailable,
    string? Reason);

public sealed record EffectiveAvailabilityIntervalDto(DateTime StartsAtUtc, DateTime EndsAtUtc);
