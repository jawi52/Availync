namespace Availync.Api.Controllers;

public static class AvailabilityTime
{
    public static DateTime ToUtc(DateTimeOffset value)
    {
        if (value.Offset != TimeSpan.Zero)
            throw new ArgumentException("A UTC timestamp (Z or +00:00) is required.", nameof(value));
        if (value.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new ArgumentException("Whole-second precision is required by DATETIME2(0).", nameof(value));
        return DateTime.SpecifyKind(value.UtcDateTime, DateTimeKind.Utc);
    }
}
