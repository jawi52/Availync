namespace Availync.Data.Availability;

/// <summary>Persisted weekly rule DTO. Times are Pakistan local minutes since midnight.</summary>
public sealed record WeeklyRuleDto(int DayOfWeek, int StartMinute, int EndMinute);

/// <summary>Persisted one-off exception DTO. Timestamps are UTC.</summary>
public sealed record AvailabilityExceptionDto(
    int ExceptionId,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsAvailable,
    string? Reason);

/// <summary>Read model consumed by the R2 engine and preview endpoint.</summary>
public sealed record ProviderAvailabilityDto(
    IReadOnlyList<WeeklyRuleDto> WeeklyRules,
    IReadOnlyList<AvailabilityExceptionDto> Exceptions);

public sealed record CreateAvailabilityExceptionCommand(
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsAvailable,
    string? Reason);

public sealed record EffectiveAvailabilityIntervalDto(DateTime StartsAtUtc, DateTime EndsAtUtc);
