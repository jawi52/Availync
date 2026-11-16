using Availync.Core.Contracts;

namespace Availync.Engine.Spatial;

/// <summary>
/// Uniform latitude/longitude grid used only to retrieve a superset of nearby provider IDs.
/// Every candidate must still pass an exact Haversine check.
/// </summary>
/// <remarks>
/// A cell is a square in degrees, not a square in kilometres. Longitude degrees get narrower
/// toward the poles, so radius queries use a conservative spherical bounding box. This is a
/// practical index for Availync's local Lahore marketplace, not a global geospatial database.
/// </remarks>
public sealed class UniformSpatialGrid : ISpatialIndex
{
    public const double DefaultCellSizeDegrees = 0.05;
    private const double CoordinateEpsilonDegrees = 1e-10;

    private readonly double _cellSizeDegrees;
    private readonly int _longitudeCellCount;
    private readonly Dictionary<CellKey, HashSet<int>> _providersByCell = new();
    private readonly Dictionary<int, ProviderLocation> _locationsByProvider = new();

    /// <param name="cellSizeDegrees">
    /// Width and height of each cell in degrees. 0.05 degrees is about 5.56 km north-south
    /// and about 4.75 km east-west at Lahore's latitude (31.5 degrees).
    /// </param>
    public UniformSpatialGrid(double cellSizeDegrees = DefaultCellSizeDegrees)
    {
        if (!double.IsFinite(cellSizeDegrees) || cellSizeDegrees <= 0.0 || cellSizeDegrees > 180.0)
            throw new ArgumentOutOfRangeException(nameof(cellSizeDegrees),
                "Cell size must be finite, greater than 0 and no more than 180 degrees.");

        _cellSizeDegrees = cellSizeDegrees;
        _longitudeCellCount = checked((int)Math.Ceiling(360.0 / cellSizeDegrees));
    }

    /// <summary>The configured cell width/height in degrees.</summary>
    public double CellSizeDegrees => _cellSizeDegrees;

    /// <summary>Number of currently indexed providers (including providers in the same cell).</summary>
    public int Count => _locationsByProvider.Count;

    /// <summary>
    /// Inserts or replaces a provider location. Re-inserting an existing ID first removes its old
    /// cell membership, so a provider can never remain indexed at stale coordinates.
    /// </summary>
    public void Insert(int providerId, double lat, double lon)
    {
        HaversineDistance.ValidateCoordinate(lat, lon, nameof(lat), nameof(lon));

        // Insert doubles as an upsert, which makes location refreshes safe and idempotent.
        Remove(providerId);

        var location = new ProviderLocation(lat, NormalizeLongitude(lon));
        var key = GetCell(location.Latitude, location.Longitude);
        if (!_providersByCell.TryGetValue(key, out var providerIds))
        {
            providerIds = new HashSet<int>();
            _providersByCell.Add(key, providerIds);
        }

        providerIds.Add(providerId);
        _locationsByProvider.Add(providerId, location);
    }

    /// <summary>
    /// Moves an existing provider to its new coordinates. The previous coordinates are read from
    /// the reverse index, so removal always targets the old cell. An unknown ID is inserted.
    /// </summary>
    public void Update(int providerId, double lat, double lon) => Insert(providerId, lat, lon);

    /// <summary>Removes a provider from its recorded old cell. Removing an unknown ID is a no-op.</summary>
    public void Remove(int providerId)
    {
        if (!_locationsByProvider.Remove(providerId, out var oldLocation))
            return;

        var oldKey = GetCell(oldLocation.Latitude, oldLocation.Longitude);
        if (!_providersByCell.TryGetValue(oldKey, out var providerIds))
            return; // Defensive: the reverse map is authoritative for the location to remove.

        providerIds.Remove(providerId);
        if (providerIds.Count == 0)
            _providersByCell.Remove(oldKey);
    }

    /// <summary>
    /// Returns provider IDs in every grid cell that can intersect the requested radius.
    /// This intentionally returns false positives; callers must apply HaversineDistance afterwards.
    /// </summary>
    public HashSet<int> QueryRadius(double lat, double lon, double radiusKm)
    {
        HaversineDistance.ValidateCoordinate(lat, lon, nameof(lat), nameof(lon));
        if (!double.IsFinite(radiusKm) || radiusKm < 0.0)
            throw new ArgumentOutOfRangeException(nameof(radiusKm), "Radius must be finite and non-negative.");

        var result = new HashSet<int>();
        if (_locationsByProvider.Count == 0)
            return result;

        // Use the spherical angular radius to construct a conservative latitude/longitude box.
        // The box contains the whole circle, so scanning its cells cannot miss an in-radius point.
        var angularRadius = radiusKm / HaversineDistance.EarthRadiusKm;
        var latitudeDelta = angularRadius * (180.0 / Math.PI);
        var minLatitude = Math.Max(-90.0, lat - latitudeDelta - CoordinateEpsilonDegrees);
        var maxLatitude = Math.Min(90.0, lat + latitudeDelta + CoordinateEpsilonDegrees);
        var minLatitudeCell = GetLatitudeCell(minLatitude);
        var maxLatitudeCell = GetLatitudeCell(maxLatitude);

        var longitudeCells = GetIntersectingLongitudeCells(lon, angularRadius, minLatitude, maxLatitude);
        foreach (var longitudeCell in longitudeCells)
        {
            for (var latitudeCell = minLatitudeCell; latitudeCell <= maxLatitudeCell; latitudeCell++)
            {
                var key = new CellKey(latitudeCell, longitudeCell);
                if (_providersByCell.TryGetValue(key, out var providerIds))
                    result.UnionWith(providerIds);
            }
        }

        return result;
    }

    private HashSet<int> GetIntersectingLongitudeCells(double centerLongitude, double angularRadius,
        double minLatitude, double maxLatitude)
    {
        // A radius of at least a quarter circumference reaches every longitude somewhere.
        if (angularRadius >= Math.PI / 2.0)
            return AllLongitudeCells();

        var furthestAbsoluteLatitude = Math.Max(Math.Abs(minLatitude), Math.Abs(maxLatitude));
        var cosine = Math.Cos(furthestAbsoluteLatitude * (Math.PI / 180.0));
        if (cosine <= 1e-12)
            return AllLongitudeCells();

        // For a spherical circle, the greatest longitude offset is asin(sin(angular)/cos(latitude)).
        // Evaluate at the furthest latitude in the bounding interval for a conservative bound.
        var ratio = Math.Sin(angularRadius) / cosine;
        if (ratio >= 1.0)
            return AllLongitudeCells();

        var longitudeDelta = Math.Asin(Math.Clamp(ratio, 0.0, 1.0)) * (180.0 / Math.PI)
                           + CoordinateEpsilonDegrees;
        if (longitudeDelta >= 180.0)
            return AllLongitudeCells();

        var center = NormalizeLongitude(centerLongitude);
        var lower = center - longitudeDelta;
        var upper = center + longitudeDelta;
        var cells = new HashSet<int>();

        // Split at the antimeridian rather than assuming 360 is an exact multiple of cell size.
        if (lower < -180.0)
        {
            AddLongitudeCellRange(cells, lower + 360.0, 180.0);
            AddLongitudeCellRange(cells, -180.0, upper);
        }
        else if (upper > 180.0)
        {
            AddLongitudeCellRange(cells, lower, 180.0);
            AddLongitudeCellRange(cells, -180.0, upper - 360.0);
        }
        else
        {
            AddLongitudeCellRange(cells, lower, upper);
        }

        return cells;
    }

    private void AddLongitudeCellRange(HashSet<int> cells, double lowerLongitude, double upperLongitude)
    {
        var lower = Math.Max(-180.0, lowerLongitude - CoordinateEpsilonDegrees);
        var upper = Math.Min(180.0, upperLongitude + CoordinateEpsilonDegrees);
        var firstCell = GetUnwrappedLongitudeCell(lower);
        var lastCell = GetUnwrappedLongitudeCell(upper);
        for (var cell = firstCell; cell <= lastCell; cell++)
            cells.Add(cell);

        // +180 and -180 are the same meridian. Stored +180 coordinates normalize into cell 0,
        // while locations immediately west of it live in the final cell (and vice versa).
        if (lower <= -180.0 + CoordinateEpsilonDegrees)
            cells.Add(_longitudeCellCount - 1);
        if (upper >= 180.0 - CoordinateEpsilonDegrees)
            cells.Add(0);
    }

    private HashSet<int> AllLongitudeCells()
    {
        var cells = new HashSet<int>();
        for (var i = 0; i < _longitudeCellCount; i++)
            cells.Add(i);
        return cells;
    }

    private CellKey GetCell(double latitude, double longitude) =>
        new(GetLatitudeCell(latitude), GetLongitudeCell(longitude));

    private int GetLatitudeCell(double latitude) => (int)Math.Floor((latitude + 90.0) / _cellSizeDegrees);

    private int GetLongitudeCell(double longitude)
    {
        var shifted = NormalizeLongitude(longitude) + 180.0;
        return Math.Clamp((int)Math.Floor(shifted / _cellSizeDegrees), 0, _longitudeCellCount - 1);
    }

    private int GetUnwrappedLongitudeCell(double longitude)
    {
        var shifted = longitude + 180.0;
        return Math.Clamp((int)Math.Floor(shifted / _cellSizeDegrees), 0, _longitudeCellCount - 1);
    }

    private static double NormalizeLongitude(double longitude)
    {
        var normalized = (longitude + 180.0) % 360.0;
        if (normalized < 0.0)
            normalized += 360.0;
        normalized -= 180.0;
        return normalized;
    }

    private readonly record struct CellKey(int LatitudeCell, int LongitudeCell);
    private readonly record struct ProviderLocation(double Latitude, double Longitude);
}
