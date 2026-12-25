using System.Text.Json;
using Availync.Engine.Spatial;

namespace Availync.Api.Services;

public sealed record RouteStepDto(
    string Instruction,
    string ManeuverType,
    string? Modifier,
    string? StreetName,
    double DistanceMeters,
    double DurationSeconds,
    double Latitude,
    double Longitude);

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
    object? RouteGeometry,
    IReadOnlyList<RouteStepDto>? Steps = null);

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
        ct.ThrowIfCancellationRequested();

        if (!string.IsNullOrWhiteSpace(_osrmBaseUrl))
        {
            try
            {
                string url = FormattableString.Invariant(
                    $"{_osrmBaseUrl}/route/v1/driving/{originLng},{originLat};{destLng},{destLat}?overview=full&geometries=geojson&steps=true");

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

                        var steps = ParseOsrmSteps(route, destLabel ?? destAddress);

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
                            geometry,
                            steps);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning(ex, "OSRM routing unavailable; returning Haversine estimate.");
            }
        }

        // Clearly labelled straight-line fallback when OSRM is not configured or unreachable
        double straightKm = HaversineDistance.CalculateKm(originLat, originLng, destLat, destLng);
        double estMinutes = Math.Max(3.0, (straightKm / 30.0) * 60.0);

        var fallbackSteps = new List<RouteStepDto>
        {
            new(
                $"Head toward {destLabel ?? destAddress ?? "customer destination"}",
                "depart",
                "straight",
                destLabel,
                Math.Round(straightKm * 1000.0, 0),
                Math.Round(estMinutes * 60.0, 0),
                originLat,
                originLng),
            new(
                $"Arrive at {destLabel ?? destAddress ?? "customer destination"}",
                "arrive",
                null,
                destAddress ?? destLabel,
                0,
                0,
                destLat,
                destLng)
        };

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
            },
            fallbackSteps);
    }

    private static List<RouteStepDto> ParseOsrmSteps(JsonElement route, string? destName)
    {
        var list = new List<RouteStepDto>();
        if (!route.TryGetProperty("legs", out var legs) || legs.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var leg in legs.EnumerateArray())
        {
            if (!leg.TryGetProperty("steps", out var stepsEl) || stepsEl.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var step in stepsEl.EnumerateArray())
            {
                var distMeters = step.TryGetProperty("distance", out var dEl) ? dEl.GetDouble() : 0;
                var durSecs = step.TryGetProperty("duration", out var tEl) ? tEl.GetDouble() : 0;
                var street = step.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String
                    ? nEl.GetString()
                    : null;

                var maneuverType = "turn";
                string? modifier = null;
                double lat = 0, lng = 0;

                if (step.TryGetProperty("maneuver", out var man))
                {
                    if (man.TryGetProperty("type", out var mt) && mt.ValueKind == JsonValueKind.String)
                        maneuverType = mt.GetString() ?? "turn";
                    if (man.TryGetProperty("modifier", out var mod) && mod.ValueKind == JsonValueKind.String)
                        modifier = mod.GetString();
                    if (man.TryGetProperty("location", out var loc) && loc.ValueKind == JsonValueKind.Array && loc.GetArrayLength() >= 2)
                    {
                        lng = loc[0].GetDouble();
                        lat = loc[1].GetDouble();
                    }
                }

                var instruction = FormatInstruction(maneuverType, modifier, street, destName);
                list.Add(new RouteStepDto(
                    instruction,
                    maneuverType,
                    modifier,
                    string.IsNullOrWhiteSpace(street) ? null : street,
                    Math.Round(distMeters, 0),
                    Math.Round(durSecs, 0),
                    lat,
                    lng));
            }
        }

        return list;
    }

    private static string FormatInstruction(string type, string? modifier, string? street, string? destName)
    {
        var onto = string.IsNullOrWhiteSpace(street) ? string.Empty : $" onto {street}";
        var modText = modifier?.Replace('_', ' ') ?? string.Empty;

        return type.ToLowerInvariant() switch
        {
            "depart" => $"Head {(!string.IsNullOrEmpty(modText) ? modText : "forward")}{onto}",
            "arrive" => $"Arrive at {destName ?? "customer destination"}",
            "roundabout" or "rotary" => $"Enter roundabout and exit{onto}",
            "fork" => $"Keep {(!string.IsNullOrEmpty(modText) ? modText : "straight")} at the fork{onto}",
            "merge" => $"Merge {(!string.IsNullOrEmpty(modText) ? modText : "")}{onto}".Trim(),
            "new name" or "continue" => $"Continue {(!string.IsNullOrEmpty(modText) ? modText : "straight")}{onto}",
            "end of road" => $"At the end of the road, turn {(!string.IsNullOrEmpty(modText) ? modText : "right")}{onto}",
            _ => !string.IsNullOrEmpty(modText)
                ? $"Turn {modText}{onto}"
                : $"Continue{onto}"
        };
    }
}
