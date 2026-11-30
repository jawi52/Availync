namespace Availync.Engine.Spatial;

public static class GeographicEligibility
{

    public static bool IsEligible(
        double customerLatitude,
        double customerLongitude,
        double customerRadiusKm,
        double providerLatitude,
        double providerLongitude,
        double providerServiceRadiusKm,
        out double distanceKm)
    {
        ValidateRadius(customerRadiusKm, nameof(customerRadiusKm));
        ValidateRadius(providerServiceRadiusKm, nameof(providerServiceRadiusKm));

        distanceKm = HaversineDistance.CalculateKm(
            customerLatitude, customerLongitude, providerLatitude, providerLongitude);

        return distanceKm <= customerRadiusKm && distanceKm <= providerServiceRadiusKm;
    }

    private static void ValidateRadius(double radiusKm, string parameterName)
    {
        if (!double.IsFinite(radiusKm) || radiusKm < 0.0)
            throw new ArgumentOutOfRangeException(parameterName, "Radius must be finite and non-negative.");
    }
}
