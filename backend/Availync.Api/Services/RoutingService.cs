using System.Text.Json;
using Availync.Engine.Spatial;

namespace Availync.Api.Services;

public sealed record RouteResultDto(
    double OriginLatitude,
    double OriginLongitude,
    string OriginSource,
    double DestinationLatitude,
    double DestinationLongitude,
    string? DestinationLabel,
    string? DestinationAddress,
    DateTime ConfirmedAtUtc,
    double DistanceKm,
    double DurationMinutes,
    string RoutingSource,
    object? RouteGeometry);

public interface IRoutingService
{
    Task<RouteResultDto> GetDirectionsAsync(
        double originLat,
        double originLng,
        string originSource,
        double destLat,
        double destLng,
        string? destLabel,
        string? destAddress,
        DateTime confirmedAtUtc,
        CancellationToken ct = default);
}

public sealed class OsrmRoutingService : IRoutingService
{
    private readonly HttpClient _httpClient;
    private readonly string? _osrmBaseUrl;
    private readonly ILogger<OsrmRoutingService> _logger;

    public OsrmRoutingService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<OsrmRoutingService> logger)
    {
        _httpClient = httpClient;
        _osrmBaseUrl = configuration["Routing:OsrmBaseUrl"]?.TrimEnd('/');
        _logger = logger;
    }

    public async Task<RouteResultDto> GetDirectionsAsync(
        double originLat,
        double originLng,
        string originSource,
        double destLat,
        double destLng,
        string? destLabel,
        string? destAddress,
        DateTime confirmedAtUtc,
        CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(_osrmBaseUrl))
        {
            try
            {
                string url = FormattableString.Invariant(
                    $"{_osrmBaseUrl}/route/v1/driving/{originLng},{originLat};{destLng},{destLat}?overview=full&geometries=geojson");

                using var response = await _httpClient.GetAsync(url, ct);
                if (response.IsSuccessStatusCode)
                {
                    await using var stream = await response.Content.ReadAsStreamAsync(ct);
                    using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                    if (doc.RootElement.TryGetProperty("routes", out var routes) && routes.GetArrayLength() > 0)
                    {
                        var route = routes[0];
                        double distKm = route.GetProperty("distance").GetDouble() / 1000.0;
                        double durMin = route.GetProperty("duration").GetDouble() / 60.0;
                        object? geometry = route.TryGetProperty("geometry", out var geom)
                            ? JsonSerializer.Deserialize<object>(geom.GetRawText())
                            : null;

                        return new RouteResultDto(
                            originLat,
                            originLng,
                            originSource,
                            destLat,
                            destLng,
                            destLabel,
                            destAddress,
                            confirmedAtUtc,
                            Math.Round(distKm, 2),
                            Math.Round(durMin, 1),
                            "OSRM",
                            geometry);
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning(ex, "OSRM routing unavailable; returning Haversine estimate.");
            }
        }

        // Clearly labelled straight-line fallback when OSRM is not configured or unreachable
        double straightKm = HaversineDistance.CalculateKm(originLat, originLng, destLat, destLng);
        double estMinutes = Math.Max(3.0, (straightKm / 30.0) * 60.0);

        return new RouteResultDto(
            originLat,
            originLng,
            originSource,
            destLat,
            destLng,
            destLabel,
            destAddress,
            confirmedAtUtc,
            Math.Round(straightKm, 2),
            Math.Round(estMinutes, 1),
            "HaversineFallback",
            new
            {
                type = "LineString",
                coordinates = new[]
                {
                    new[] { originLng, originLat },
                    new[] { destLng, destLat }
                }
            });
    }
}
