using Availync.Engine.Spatial;
using Xunit.Abstractions;

namespace Availync.Tests.Spatial;

public sealed class UniformSpatialGridTests
{
    private readonly ITestOutputHelper _output;

    public UniformSpatialGridTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void Query_ReturnsProviderInSameCell()
    {
        var grid = new UniformSpatialGrid();
        grid.Insert(1, 31.5204, 74.3587);

        var candidates = grid.QueryRadius(31.5204, 74.3587, 0.1);

        Assert.Contains(1, candidates);
    }

    [Fact]
    public void Query_IncludesProvidersAcrossLatitudeAndLongitudeCellBoundaries()
    {
        const double cellSize = UniformSpatialGrid.DefaultCellSizeDegrees;
        // Both values are exact grid boundaries for the configured origin (-90, -180).
        var boundaryLatitude = -90.0 + 2430 * cellSize;
        var boundaryLongitude = -180.0 + 5085 * cellSize;
        var grid = new UniformSpatialGrid(cellSize);

        grid.Insert(1, boundaryLatitude, boundaryLongitude);
        grid.Insert(2, boundaryLatitude + 0.0001, boundaryLongitude + 0.0001);
        grid.Insert(3, boundaryLatitude - 0.0001, boundaryLongitude - 0.0001);

        var candidates = grid.QueryRadius(boundaryLatitude, boundaryLongitude, 0.1);

        Assert.Contains(1, candidates);
        Assert.Contains(2, candidates);
        Assert.Contains(3, candidates);
    }

    [Fact]
    public void Query_WithRadiusLargerThanOneCell_IncludesDistantNeighbourCells()
    {
        var grid = new UniformSpatialGrid(0.05);
        grid.Insert(10, 31.52, 74.35);
        grid.Insert(11, 31.80, 74.65);

        var candidates = grid.QueryRadius(31.52, 74.35, 50.0);

        Assert.Contains(10, candidates);
        Assert.Contains(11, candidates);
    }

    [Fact]
    public void InsertSameProviderId_UpdatesOldLocationInsteadOfDuplicating()
    {
        var grid = new UniformSpatialGrid();
        grid.Insert(7, 31.52, 74.35);
        grid.Update(7, 33.68, 73.05);

        var oldArea = grid.QueryRadius(31.52, 74.35, 0.1);
        var newArea = grid.QueryRadius(33.68, 73.05, 0.1);

        Assert.DoesNotContain(7, oldArea);
        Assert.Contains(7, newArea);
        Assert.Equal(1, grid.Count);
    }

    [Fact]
    public void Remove_UsesStoredOldCoordinatesAndIsIdempotent()
    {
        var grid = new UniformSpatialGrid();
        grid.Insert(4, 31.52, 74.35);
        grid.Insert(5, 31.52, 74.35); // Same cell: removing one must not remove its neighbour.

        grid.Remove(4);
        grid.Remove(4);
        var candidates = grid.QueryRadius(31.52, 74.35, 0.1);

        Assert.DoesNotContain(4, candidates);
        Assert.Contains(5, candidates);
        Assert.Equal(1, grid.Count);
    }

    [Fact]
    public void QueryAtZeroRadius_IncludesExactCoordinate()
    {
        var grid = new UniformSpatialGrid();
        grid.Insert(1, 31.5204, 74.3587);

        Assert.Contains(1, grid.QueryRadius(31.5204, 74.3587, 0));
    }

    [Fact]
    public void QueryAcrossAntimeridian_DoesNotMissNearbyProvider()
    {
        var grid = new UniformSpatialGrid(7.0); // Deliberately does not divide 360 evenly.
        grid.Insert(1, 0, 179.9);
        grid.Insert(2, 0, -179.9);

        var candidates = grid.QueryRadius(0, 179.9, 30);

        Assert.Contains(1, candidates);
        Assert.Contains(2, candidates);
    }

    [Fact]
    public void QueryTouchingPositive180Degrees_IncludesBothEquivalentMeridianCells()
    {
        var grid = new UniformSpatialGrid(7.0);
        grid.Insert(1, 0, 179.999);
        grid.Insert(2, 0, -180.0);
        grid.Insert(3, 0, 180.0);

        var candidates = grid.QueryRadius(0, 179.95, 6);

        Assert.Contains(1, candidates);
        Assert.Contains(2, candidates);
        Assert.Contains(3, candidates);
    }

    [Fact]
    public void QueryNearPole_UsesAllLongitudeCellsWhenNecessary()
    {
        var grid = new UniformSpatialGrid();
        grid.Insert(1, 89.99, -120);
        grid.Insert(2, 89.99, 120);

        var candidates = grid.QueryRadius(89.99, 0, 5);

        Assert.Contains(1, candidates);
        Assert.Contains(2, candidates);
    }

    [Fact]
    public void RandomizedQueries_AreSupersetOfBruteForceAcrossAtLeastTenThousandPoints()
    {
        const int pointCount = 10_000;
        const int queryCount = 350;
        const int seed = 20261115;
        var random = new Random(seed);
        var grid = new UniformSpatialGrid(0.05);
        var points = new (int Id, double Lat, double Lon)[pointCount];

        // Lahore-area distribution intentionally spans many grid cells.
        for (var i = 0; i < pointCount; i++)
        {
            var point = (Id: i + 1,
                Lat: 31.15 + random.NextDouble() * 0.75,
                Lon: 73.95 + random.NextDouble() * 0.85);
            points[i] = point;
            grid.Insert(point.Id, point.Lat, point.Lon);
        }

        long totalCandidates = 0;
        long totalFalsePositives = 0;
        long totalTrueMatches = 0;

        for (var queryIndex = 0; queryIndex < queryCount; queryIndex++)
        {
            var queryLat = 31.15 + random.NextDouble() * 0.75;
            var queryLon = 73.95 + random.NextDouble() * 0.85;
            var radiusKm = 0.1 + random.NextDouble() * 49.9;
            var candidates = grid.QueryRadius(queryLat, queryLon, radiusKm);

            foreach (var point in points)
            {
                var exactDistance = HaversineDistance.CalculateKm(queryLat, queryLon, point.Lat, point.Lon);
                if (exactDistance <= radiusKm)
                {
                    totalTrueMatches++;
                    Assert.Contains(point.Id, candidates);
                }
            }

            totalCandidates += candidates.Count;
            foreach (var candidateId in candidates)
            {
                var point = points[candidateId - 1];
                if (HaversineDistance.CalculateKm(queryLat, queryLon, point.Lat, point.Lon) > radiusKm)
                    totalFalsePositives++;
            }
        }

        var falsePositiveRatio = totalCandidates == 0
            ? 0.0
            : (double)totalFalsePositives / totalCandidates;

        _output.WriteLine($"R1 randomized spatial-grid verification");
        _output.WriteLine($"Seed: {seed}; indexed points: {pointCount:N0}; queries: {queryCount:N0}");
        _output.WriteLine($"True in-radius matches checked: {totalTrueMatches:N0}");
        _output.WriteLine($"Candidates returned: {totalCandidates:N0}");
        _output.WriteLine($"False-positive candidates: {totalFalsePositives:N0}");
        _output.WriteLine($"False-positive ratio: {falsePositiveRatio:P2}");
        _output.WriteLine("Invariant: every brute-force in-radius provider was present in the grid candidate set.");

        Assert.True(totalTrueMatches > 0, "The deterministic workload should include true matches.");
        Assert.True(totalCandidates >= totalTrueMatches,
            "A candidate superset cannot contain fewer items than the exact in-radius result.");
    }

    [Fact]
    public void InvalidCellSizeOrQueryArguments_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new UniformSpatialGrid(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UniformSpatialGrid(double.NaN));

        var grid = new UniformSpatialGrid();
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.QueryRadius(91, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.QueryRadius(0, 181, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.QueryRadius(0, 0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.QueryRadius(0, 0, double.PositiveInfinity));
    }
}
