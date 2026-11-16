namespace Availync.Engine.Ranking;

/// <summary>
/// TEMPORARY: private copy of the straight-line (great-circle) distance until Uzair's
/// Haversine is merged into main. Then delete this file and call his version instead.
/// This is straight-line distance, NOT road distance.
/// </summary>
internal static class TempHaversine
{
    private const double EarthRadiusKm = 6371.0;

    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        double dLat = ToRad(lat2 - lat1);
        double dLon = ToRad(lon2 - lon1);
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                 + Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2))
                 * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1.0, Math.Sqrt(a)));
    }

    private static double ToRad(double deg) => deg * Math.PI / 180.0;
}