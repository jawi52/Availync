using Availync.Api.Controllers;
using Availync.Data.Availability;

namespace Availync.Tests.AvailabilityApi;

public sealed class AvailabilityRuleMergerTests
{
    [Fact]
    public void MergesOverlappingAndTouchingRules_WithoutCrossingDays()
    {
        var input = new[]
        {
            new WeeklyRuleDto(1, 600, 720),
            new WeeklyRuleDto(1, 700, 780),
            new WeeklyRuleDto(1, 780, 900),
            new WeeklyRuleDto(2, 700, 800),
            new WeeklyRuleDto(1, 100, 200)
        };

        var result = AvailabilityRuleMerger.ValidateAndMerge(input);

        Assert.Null(result.Error);
        Assert.Equal(new[]
        {
            new WeeklyRuleDto(1, 100, 200),
            new WeeklyRuleDto(1, 600, 900),
            new WeeklyRuleDto(2, 700, 800)
        }, result.Rules);
    }

    [Theory]
    [InlineData(-1, 0, 10)]
    [InlineData(7, 0, 10)]
    [InlineData(0, -1, 10)]
    [InlineData(0, 10, 10)]
    [InlineData(0, 10, 1441)]
    public void RejectsInvalidRule(int day, int start, int end)
    {
        var result = AvailabilityRuleMerger.ValidateAndMerge(new[] { new WeeklyRuleDto(day, start, end) });
        Assert.Null(result.Rules);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void EmptyRuleSetIsValidAndMeansNoWeeklyAvailability()
    {
        var result = AvailabilityRuleMerger.ValidateAndMerge(Array.Empty<WeeklyRuleDto>());
        Assert.Null(result.Error);
        Assert.Empty(result.Rules!);
    }
}
