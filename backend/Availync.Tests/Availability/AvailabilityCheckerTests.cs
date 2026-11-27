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
            new WeeklyAvailabilityRule(1, 23 * 60, 1440), // Monday 23:00–24:00 PKT
            new WeeklyAvailabilityRule(2, 0, 2 * 60));    // Tuesday 00:00–02:00 PKT

        // Monday 18:00 UTC is Monday 23:00 PKT; 20:00 UTC is Tuesday 01:00 PKT.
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

        // 2026-01-04 is Sunday; 04:00 UTC is 09:00 in Pakistan.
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
