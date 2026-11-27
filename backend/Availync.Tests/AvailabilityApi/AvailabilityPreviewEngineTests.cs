using Availync.Core.Models;
using Availync.Engine.Availability;

namespace Availync.Tests.AvailabilityApi;

public sealed class AvailabilityPreviewEngineTests
{
    [Fact]
    public void EffectivePreviewUnionsWeeklyAndExtraThenSubtractsBlocks()
    {
        // 2026-11-27 is Friday (day 5). PKT 09:00-17:00 maps to UTC 04:00-12:00.
        var date = new DateTime(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc);
        var provider = new Provider
        {
            WeeklyRules = new() { new WeeklyAvailabilityRule(5, 540, 1020) },
            Exceptions = new()
            {
                new AvailabilityException(date.AddHours(13), date.AddHours(15), true),
                new AvailabilityException(date.AddHours(7), date.AddHours(8), false)
            },
            BookedJobs = new()
        };

        var actual = new AvailabilityChecker().GetEffectiveAvailabilityIntervals(
            provider, date, date.AddDays(1));

        Assert.Equal(new[]
        {
            new TimeInterval(date.AddHours(4), date.AddHours(7)),
            new TimeInterval(date.AddHours(8), date.AddHours(12)),
            new TimeInterval(date.AddHours(13), date.AddHours(15))
        }, actual);
    }

    [Fact]
    public void PreviewClipsIntervalsToRequestedRange()
    {
        var date = new DateTime(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc);
        var provider = new Provider
        {
            WeeklyRules = new() { new WeeklyAvailabilityRule(5, 540, 1020) },
            Exceptions = new(),
            BookedJobs = new()
        };
        var actual = new AvailabilityChecker().GetEffectiveAvailabilityIntervals(
            provider, date.AddHours(5), date.AddHours(6));
        Assert.Equal(new[] { new TimeInterval(date.AddHours(5), date.AddHours(6)) }, actual);
    }
}
