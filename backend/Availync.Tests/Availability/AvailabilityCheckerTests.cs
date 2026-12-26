using Availync.Core.Models;
using Availync.Engine.Availability;

namespace Availync.Tests.Availability;

public sealed class AvailabilityCheckerTests
{
    private readonly AvailabilityChecker _checker = new();

    [Fact]
    public void SingleWeeklyRule_AllowsRequestFullyInsideRule()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 4, 0), Utc(2026, 1, 5, 5, 0));

        Assert.True(result.IsAvailable);
        Assert.Null(result.RejectionReason);
        Assert.True(_checker.IsAvailable(provider, Utc(2026, 1, 5, 4, 0), Utc(2026, 1, 5, 5, 0)));
    }

    [Fact]
    public void OverlappingWeeklyRules_AreMergedAndDoNotThrow()
    {
        var provider = ProviderWithRules(
            new WeeklyAvailabilityRule(1, 9 * 60, 13 * 60),
            new WeeklyAvailabilityRule(1, 12 * 60, 17 * 60));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 7, 0), Utc(2026, 1, 5, 11, 0));

        Assert.True(result.IsAvailable);
    }

    [Fact]
    public void ExtraAvailabilityException_AllowsTimeOutsideWeeklyRules()
    {
        var provider = ProviderWithRules();
        provider.Exceptions.Add(new AvailabilityException(
            Utc(2026, 1, 5, 20, 0), Utc(2026, 1, 5, 22, 0), true));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 20, 30), Utc(2026, 1, 5, 21, 30));

        Assert.True(result.IsAvailable);
    }

    [Fact]
    public void OverlappingExtraAvailabilityExceptions_AreMerged()
    {
        var provider = ProviderWithRules();
        provider.Exceptions.Add(new AvailabilityException(
            Utc(2026, 1, 5, 20, 0), Utc(2026, 1, 5, 21, 0), true));
        provider.Exceptions.Add(new AvailabilityException(
            Utc(2026, 1, 5, 20, 30), Utc(2026, 1, 5, 22, 0), true));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 20, 15), Utc(2026, 1, 5, 21, 45));

        Assert.True(result.IsAvailable);
    }

    [Fact]
    public void BlockedExceptionInsideWeeklyRule_RejectsRequest()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        provider.Exceptions.Add(new AvailabilityException(
            Utc(2026, 1, 5, 6, 0), Utc(2026, 1, 5, 7, 0), false));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 5, 30), Utc(2026, 1, 5, 7, 30));

        Assert.False(result.IsAvailable);
        Assert.Equal("blocked by exception", result.RejectionReason);
    }

    [Fact]
    public void BlockedExceptionTouchingRequestEnd_DoesNotBlockHalfOpenRequest()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        provider.Exceptions.Add(new AvailabilityException(
            Utc(2026, 1, 5, 5, 0), Utc(2026, 1, 5, 6, 0), false));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 4, 0), Utc(2026, 1, 5, 5, 0));

        Assert.True(result.IsAvailable);
    }

    [Fact]
    public void BlockedExceptionAlwaysBeatsExtraAvailability()
    {
        var provider = ProviderWithRules();
        provider.Exceptions.Add(new AvailabilityException(
            Utc(2026, 1, 5, 4, 0), Utc(2026, 1, 5, 12, 0), true));
        provider.Exceptions.Add(new AvailabilityException(
            Utc(2026, 1, 5, 6, 0), Utc(2026, 1, 5, 7, 0), false));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 5, 30), Utc(2026, 1, 5, 7, 30));

        Assert.False(result.IsAvailable);
        Assert.Equal("blocked by exception", result.RejectionReason);
    }

    [Fact]
    public void RequestCrossingMidnight_CombinesAdjacentDailyRules()
    {
        var provider = ProviderWithRules(
            new WeeklyAvailabilityRule(1, 23 * 60, 1440),
            new WeeklyAvailabilityRule(2, 0, 2 * 60));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 18, 0), Utc(2026, 1, 5, 20, 0));

        Assert.True(result.IsAvailable);
    }

    [Fact]
    public void RequestExactlyAtRuleStartAndEnd_IsAvailable()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 4, 0), Utc(2026, 1, 5, 12, 0));

        Assert.True(result.IsAvailable);
    }

    [Fact]
    public void RequestStartingExactlyAtRuleEnd_IsUnavailable()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 12, 0), Utc(2026, 1, 5, 13, 0));

        Assert.False(result.IsAvailable);
        Assert.Equal("outside weekly hours", result.RejectionReason);
    }

    [Fact]
    public void RequestOneMinutePastRuleEnd_IsRejected()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 4, 0), Utc(2026, 1, 5, 12, 1));

        Assert.False(result.IsAvailable);
        Assert.Equal("outside weekly hours", result.RejectionReason);
    }

    [Fact]
    public void BusyJobOverlap_RejectsRequest()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        provider.BookedJobs.Add(new TimeInterval(Utc(2026, 1, 5, 4, 30), Utc(2026, 1, 5, 5, 30)));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 4, 0), Utc(2026, 1, 5, 5, 0));

        Assert.False(result.IsAvailable);
        Assert.Equal("already booked", result.RejectionReason);
    }

    [Fact]
    public void BusyJobTouchingRequestEnd_DoesNotOverlapHalfOpenRequest()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        provider.BookedJobs.Add(new TimeInterval(Utc(2026, 1, 5, 5, 0), Utc(2026, 1, 5, 6, 0)));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 4, 0), Utc(2026, 1, 5, 5, 0));

        Assert.True(result.IsAvailable);
    }

    [Fact]
    public void DayWithoutRules_IsUnavailable()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(2, 9 * 60, 17 * 60));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 4, 0), Utc(2026, 1, 5, 5, 0));

        Assert.False(result.IsAvailable);
        Assert.Equal("outside weekly hours", result.RejectionReason);
    }

    [Fact]
    public void SundayUsesDayZero()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(0, 9 * 60, 10 * 60));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 4, 4, 0), Utc(2026, 1, 4, 5, 0));

        Assert.True(result.IsAvailable);
    }

    [Fact]
    public void AdjacentWeeklyRules_FormContinuousAvailability()
    {
        var provider = ProviderWithRules(
            new WeeklyAvailabilityRule(1, 9 * 60, 12 * 60),
            new WeeklyAvailabilityRule(1, 12 * 60, 17 * 60));

        var result = _checker.CheckAvailability(provider, Utc(2026, 1, 5, 4, 0), Utc(2026, 1, 5, 12, 0));

        Assert.True(result.IsAvailable);
    }

    [Fact]
    public void InvalidRequestInterval_Throws()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));

        Assert.Throws<ArgumentException>(() =>
            _checker.CheckAvailability(provider, Utc(2026, 1, 5, 5, 0), Utc(2026, 1, 5, 4, 0)));
    }

    [Fact]
    public void InvalidOvernightWeeklyRule_ThrowsInsteadOfSilentlyChangingMeaning()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 23 * 60, 60));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _checker.CheckAvailability(provider, Utc(2026, 1, 5, 18, 0), Utc(2026, 1, 5, 19, 0)));
    }

    [Fact]
    public void UnspecifiedDateTimes_AreInterpretedAsUtc()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        var start = DateTime.SpecifyKind(new DateTime(2026, 1, 5, 4, 0, 0), DateTimeKind.Unspecified);
        var end = DateTime.SpecifyKind(new DateTime(2026, 1, 5, 5, 0, 0), DateTimeKind.Unspecified);

        Assert.True(_checker.IsAvailable(provider, start, end));
    }

    [Fact]
    public void LocalDateTimes_AreRejectedToAvoidMachineTimeZoneDependence()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        var start = DateTime.SpecifyKind(new DateTime(2026, 1, 5, 4, 0, 0), DateTimeKind.Local);
        var end = DateTime.SpecifyKind(new DateTime(2026, 1, 5, 5, 0, 0), DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() => _checker.CheckAvailability(provider, start, end));
    }

    [Fact]
    public void RandomizedCases_MatchMinuteByMinuteReferenceSimulation()
    {
        const int seed = 20261127;
        const int iterations = 500;
        var random = new Random(seed);
        var requestBase = Utc(2026, 1, 4, 0, 0);

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            var provider = new Provider();
            var ruleCount = random.Next(0, 15);
            for (var i = 0; i < ruleCount; i++)
            {
                var startMinute = random.Next(0, 1439);
                var duration = random.Next(1, Math.Min(180, 1440 - startMinute) + 1);
                provider.WeeklyRules.Add(new WeeklyAvailabilityRule(
                    random.Next(0, 7), startMinute, startMinute + duration));
            }

            var exceptionCount = random.Next(0, 8);
            for (var i = 0; i < exceptionCount; i++)
            {
                var start = requestBase.AddMinutes(random.Next(0, 2 * 24 * 60));
                var end = start.AddMinutes(random.Next(1, 240));
                provider.Exceptions.Add(new AvailabilityException(start, end, random.Next(2) == 0));
            }

            var busyCount = random.Next(0, 6);
            for (var i = 0; i < busyCount; i++)
            {
                var start = requestBase.AddMinutes(random.Next(0, 2 * 24 * 60));
                provider.BookedJobs.Add(new TimeInterval(start, start.AddMinutes(random.Next(1, 180))));
            }

            var requestStart = requestBase.AddMinutes(random.Next(0, 2 * 24 * 60));
            var requestEnd = requestStart.AddMinutes(random.Next(1, 240));

            var expected = MinuteByMinuteOracle(provider, requestStart, requestEnd);
            var actual = _checker.IsAvailable(provider, requestStart, requestEnd);

            Assert.True(expected == actual,
                $"Mismatch at iteration {iteration}, seed {seed}, request [{requestStart:O}, {requestEnd:O}).");
        }
    }

    [Fact]
    public void CheckAvailabilityWithTolerance_ReturnsExactMatchWhenWindowFits()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));

        var result = _checker.CheckAvailabilityWithTolerance(
            provider, Utc(2026, 1, 5, 5, 0), Utc(2026, 1, 5, 6, 0), toleranceMinutes: 60);

        Assert.True(result.IsExactMatch);
        Assert.False(result.IsNearMiss);
        Assert.Equal(0, result.OffsetMinutes);
        Assert.Null(result.Reason);
    }

    [Fact]
    public void CheckAvailabilityWithTolerance_FindsAfterAndBeforeNearMisses()
    {
        // Monday 09:00-17:00 PKT = 04:00-12:00 UTC
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        // Block 05:00-05:30 UTC (10:00-10:30 PKT) -> request 05:00-06:00 can shift +30 min to 05:30-06:30
        provider.BookedJobs.Add(new TimeInterval(Utc(2026, 1, 5, 5, 0), Utc(2026, 1, 5, 5, 30)));

        var after = _checker.CheckAvailabilityWithTolerance(
            provider, Utc(2026, 1, 5, 5, 0), Utc(2026, 1, 5, 6, 0), toleranceMinutes: 60, stepMinutes: 15);
        Assert.True(after.IsNearMiss);
        Assert.Equal(30, after.OffsetMinutes);
        Assert.Equal("Available 30 min after requested time", after.Reason);
        Assert.Equal(Utc(2026, 1, 5, 5, 30), after.SuggestedStartUtc);
        Assert.Equal(Utc(2026, 1, 5, 6, 30), after.SuggestedEndUtc);

        // Request starting at 04:00-05:00 PKT is 03:30-04:30 UTC -> rule starts at 04:00 UTC (+30 min)
        var beforeProvider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        // Request 11:30-12:30 UTC (ends 30 min past 12:00 UTC rule end) -> shifts -30 min to 11:00-12:00
        var before = _checker.CheckAvailabilityWithTolerance(
            beforeProvider, Utc(2026, 1, 5, 11, 30), Utc(2026, 1, 5, 12, 30), toleranceMinutes: 60, stepMinutes: 15);
        Assert.True(before.IsNearMiss);
        Assert.Equal(-30, before.OffsetMinutes);
        Assert.Equal("Available 30 min before requested time", before.Reason);
    }

    [Fact]
    public void CheckAvailabilityWithTolerance_PrefersCloserOffsetAndPositiveOnTie()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        // Block 06:00-06:30 UTC so request 05:30-06:30 can shift -30 (05:00-06:00) OR +60 (06:30-07:30)
        provider.BookedJobs.Add(new TimeInterval(Utc(2026, 1, 5, 6, 0), Utc(2026, 1, 5, 6, 30)));
        var closerBefore = _checker.CheckAvailabilityWithTolerance(
            provider, Utc(2026, 1, 5, 5, 30), Utc(2026, 1, 5, 6, 30), toleranceMinutes: 60, stepMinutes: 15);
        Assert.True(closerBefore.IsNearMiss);
        Assert.Equal(-30, closerBefore.OffsetMinutes);

        // Symmetric tie: single 15-min block at 06:00-06:15 UTC, request 05:45-06:30 -> -45 (05:00-05:45) and +30 (06:15-07:00)
        var tieProvider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        tieProvider.BookedJobs.Add(new TimeInterval(Utc(2026, 1, 5, 6, 0), Utc(2026, 1, 5, 6, 30)));
        var tie = _checker.CheckAvailabilityWithTolerance(
            tieProvider, Utc(2026, 1, 5, 6, 0), Utc(2026, 1, 5, 6, 30), toleranceMinutes: 60, stepMinutes: 15);
        Assert.True(tie.IsNearMiss);
        Assert.Equal(30, tie.OffsetMinutes); // +30 wins tie over -30
    }

    [Fact]
    public void CheckAvailabilityWithTolerance_ReturnsUnavailableBeyondToleranceOrZeroTolerance()
    {
        var provider = ProviderWithRules(new WeeklyAvailabilityRule(1, 9 * 60, 17 * 60));
        provider.BookedJobs.Add(new TimeInterval(Utc(2026, 1, 5, 4, 0), Utc(2026, 1, 5, 10, 0)));

        var zero = _checker.CheckAvailabilityWithTolerance(
            provider, Utc(2026, 1, 5, 5, 0), Utc(2026, 1, 5, 6, 0), toleranceMinutes: 0);
        Assert.False(zero.IsUsable);

        var tooFar = _checker.CheckAvailabilityWithTolerance(
            provider, Utc(2026, 1, 5, 5, 0), Utc(2026, 1, 5, 6, 0), toleranceMinutes: 60);
        Assert.False(tooFar.IsUsable);
        Assert.Equal("already booked", tooFar.RejectionReason);
    }

    [Fact]
    public void IsFullyCovered_BinarySearch_HandlesManyDisjointIntervalsAndBoundaries()
    {
        var provider = ProviderWithRules();
        // 20 disjoint 30-min available windows across a day
        for (int i = 0; i < 20; i++)
        {
            var start = Utc(2026, 1, 5, 0, 0).AddMinutes(i * 60);
            provider.Exceptions.Add(new AvailabilityException(start, start.AddMinutes(30), true));
        }

        Assert.True(_checker.IsAvailable(provider, Utc(2026, 1, 5, 0, 0), Utc(2026, 1, 5, 0, 30)));
        Assert.True(_checker.IsAvailable(provider, Utc(2026, 1, 5, 19, 0), Utc(2026, 1, 5, 19, 30)));
        Assert.False(_checker.IsAvailable(provider, Utc(2026, 1, 5, 10, 15), Utc(2026, 1, 5, 10, 45))); // crosses gap
        Assert.False(_checker.IsAvailable(provider, Utc(2026, 1, 5, 20, 0), Utc(2026, 1, 5, 20, 30))); // after last
    }

    private static bool MinuteByMinuteOracle(Provider provider, DateTime startUtc, DateTime endUtc)
    {
        for (var instant = startUtc; instant < endUtc; instant = instant.AddMinutes(1))
        {
            var local = instant.AddHours(5);
            var minuteOfDay = (int)local.TimeOfDay.TotalMinutes;
            var inWeekly = provider.WeeklyRules.Any(rule =>
                rule.DayOfWeek == (int)local.DayOfWeek &&
                rule.StartMinute <= minuteOfDay &&
                minuteOfDay < rule.EndMinute);

            var inExtra = provider.Exceptions.Any(exception =>
                exception.IsAvailable && exception.StartsAtUtc <= instant && instant < exception.EndsAtUtc);

            var blocked = provider.Exceptions.Any(exception =>
                !exception.IsAvailable && exception.StartsAtUtc <= instant && instant < exception.EndsAtUtc);

            var busy = provider.BookedJobs.Any(interval =>
                interval.Start <= instant && instant < interval.End);

            if ((!inWeekly && !inExtra) || blocked || busy)
                return false;
        }

        return true;
    }

    private static Provider ProviderWithRules(params WeeklyAvailabilityRule[] rules) =>
        new() { WeeklyRules = rules.ToList() };

    private static DateTime Utc(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);
}
