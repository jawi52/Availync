using Availync.Api.Controllers;

namespace Availync.Tests.AvailabilityApi;

public sealed class AvailabilityTimeTests
{
    [Fact]
    public void ConvertsUtcOffsetZeroToUtcDateTime()
    {
        var value = new DateTimeOffset(2026, 11, 27, 12, 30, 0, TimeSpan.Zero);
        var result = AvailabilityTime.ToUtc(value);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
        Assert.Equal(value.UtcDateTime, result);
    }

    [Fact]
    public void RejectsNonUtcOffsetInsteadOfSilentlyChangingApiMeaning()
    {
        var value = new DateTimeOffset(2026, 11, 27, 17, 30, 0, TimeSpan.FromHours(5));
        Assert.Throws<ArgumentException>(() => AvailabilityTime.ToUtc(value));
    }

    [Fact]
    public void RejectsSubsecondPrecisionBecauseSqlSchemaUsesDateTime2Zero()
    {
        var value = new DateTimeOffset(2026, 11, 27, 12, 30, 0, 125, TimeSpan.Zero);
        Assert.Throws<ArgumentException>(() => AvailabilityTime.ToUtc(value));
    }
}
