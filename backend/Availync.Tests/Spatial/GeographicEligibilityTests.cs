using Availync.Engine.Spatial;

namespace Availync.Tests.Spatial;

public sealed class GeographicEligibilityTests
{
    [Fact]
    public void Eligible_WhenInsideBothCustomerAndProviderRadii()
    {
        var eligible = GeographicEligibility.IsEligible(
            31.5204, 74.3587, 10,
            31.55, 74.36, 5,
            out var distanceKm);

        Assert.True(eligible);
        Assert.InRange(distanceKm, 0, 5);
    }

    [Fact]
    public void Ineligible_WhenOutsideCustomerRadius()
    {
        var eligible = GeographicEligibility.IsEligible(
            31.5204, 74.3587, 1,
            31.60, 74.36, 100,
            out var distanceKm);

        Assert.False(eligible);
        Assert.True(distanceKm > 1);
    }

    [Fact]
    public void Ineligible_WhenOutsideProviderServiceRadius()
    {
        var eligible = GeographicEligibility.IsEligible(
            31.5204, 74.3587, 100,
            31.60, 74.36, 1,
            out var distanceKm);

        Assert.False(eligible);
        Assert.True(distanceKm > 1);
    }

    [Fact]
    public void InvalidRadius_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GeographicEligibility.IsEligible(
            0, 0, -1, 0, 0, 1, out _));
    }
}
