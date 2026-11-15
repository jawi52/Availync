using Availync.Engine.Spatial;

namespace Availync.Tests.Spatial;

public sealed class HaversineDistanceTests
{
    [Fact]
    public void SamePoint_HasZeroDistance()
    {
        Assert.Equal(0.0, HaversineDistance.CalculateKm(31.5204, 74.3587, 31.5204, 74.3587), 10);
    }

    [Fact]
    public void Distance_IsSymmetric()
    {
        var forward = HaversineDistance.CalculateKm(31.5204, 74.3587, 33.6844, 73.0479);
        var reverse = HaversineDistance.CalculateKm(33.6844, 73.0479, 31.5204, 74.3587);

        Assert.Equal(forward, reverse, 10);
    }

    [Fact]
    public void LahoreToIslamabad_IsApproximately270Kilometres()
    {
        var distance = HaversineDistance.CalculateKm(31.5204, 74.3587, 33.6844, 73.0479);
        Assert.InRange(distance, 269.5, 270.8);
    }

    [Fact]
    public void LahoreToKarachi_IsApproximately1033Kilometres()
    {
        var distance = HaversineDistance.CalculateKm(31.5204, 74.3587, 24.8607, 67.0011);
        Assert.InRange(distance, 1032.0, 1034.0);
    }

    [Fact]
    public void AntimeridianCoordinates_UseTheShortGreatCircleArc()
    {
        var distance = HaversineDistance.CalculateKm(0, 179.9, 0, -179.9);
        Assert.InRange(distance, 22.0, 22.4);
    }

    [Theory]
    [InlineData(91, 0)]
    [InlineData(-91, 0)]
    [InlineData(0, 181)]
    [InlineData(0, -181)]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    public void InvalidCoordinates_Throw(double latitude, double longitude)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HaversineDistance.CalculateKm(latitude, longitude, 0, 0));
    }
}
