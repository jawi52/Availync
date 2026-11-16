namespace Availync.Engine.Spatial;

/// <summary>
/// Calculates great-circle (straight-line over the Earth's surface) distance.
/// This is not road-network distance or estimated travel time.
/// </summary>
public static class HaversineDistance
{
    // Mean Earth radius. Keeping one documented constant makes results deterministic.
    public const double EarthRadiusKm = 6371.0088;

    /// <summary>Returns the great-circle distance between two WGS-84-style coordinates, in kilometres.</summary>
    public static double CalculateKm(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        ValidateCoordinate(latitude1, longitude1, nameof(latitude1), nameof(longitude1));
        ValidateCoordinate(latitude2, longitude2, nameof(latitude2), nameof(longitude2));

        var latitudeDelta = ToRadians(latitude2 - latitude1);
        var longitudeDelta = ToRadians(longitude2 - longitude1);
        var latitude1Radians = ToRadians(latitude1);
        var latitude2Radians = ToRadians(latitude2);

        var sinHalfLatitude = Math.Sin(latitudeDelta / 2.0);
        var sinHalfLongitude = Math.Sin(longitudeDelta / 2.0);
        var a = sinHalfLatitude * sinHalfLatitude
              + Math.Cos(latitude1Radians) * Math.Cos(latitude2Radians)
              * sinHalfLongitude * sinHalfLongitude;

        // Floating-point rounding can put a a tiny amount outside [0, 1].
        a = Math.Clamp(a, 0.0, 1.0);
        return 2.0 * EarthRadiusKm * Math.Asin(Math.Sqrt(a));
    }

    internal static void ValidateCoordinate(double latitude, double longitude,
        string latitudeParameterName = "latitude", string longitudeParameterName = "longitude")
    {
        if (!double.IsFinite(latitude) || latitude < -90.0 || latitude > 90.0)
            throw new ArgumentOutOfRangeException(latitudeParameterName, "Latitude must be finite and between -90 and 90 degrees.");

        if (!double.IsFinite(longitude) || longitude < -180.0 || longitude > 180.0)
            throw new ArgumentOutOfRangeException(longitudeParameterName, "Longitude must be finite and between -180 and 180 degrees.");
    }

    private static double ToRadians(double degrees) => degrees * (Math.PI / 180.0);
}
