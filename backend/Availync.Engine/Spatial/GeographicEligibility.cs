namespace Availync.Engine.Spatial;

/// <summary>Applies the exact geographic constraint after spatial candidate retrieval.</summary>
public static class GeographicEligibility
{
    /// <summary>
    /// A provider is geographically eligible only when the straight-line distance is within
    /// BOTH the customer's requested search radius and the provider's own service radius.
    /// </summary>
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
