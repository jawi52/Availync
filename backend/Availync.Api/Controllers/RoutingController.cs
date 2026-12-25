using Availync.Api.Auth;
using Availync.Api.Services;
using Availync.Data;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/jobs")]
[Authorize(Policy = AuthPolicies.Provider)]
public sealed class RoutingController : ControllerBase
{
    private readonly ISqlConnectionFactory _connectionFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IRoutingService _routingService;

    public RoutingController(
        ISqlConnectionFactory connectionFactory,
        ICurrentUser currentUser,
        IRoutingService routingService)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _routingService = routingService ?? throw new ArgumentNullException(nameof(routingService));
    }

    [HttpGet("{jobId:int}/directions")]
    public async Task<IActionResult> GetDirections(
        int jobId,
        [FromQuery] double? originLat = null,
        [FromQuery] double? originLng = null,
        CancellationToken ct = default)
    {
        if (originLat.HasValue != originLng.HasValue)
        {
            return BadRequest(new { error = "ValidationError", message = "Both originLat and originLng must be provided together." });
        }

        if (originLat.HasValue && (originLat.Value is < -90 or > 90 || originLng!.Value is < -180 or > 180))
        {
            return BadRequest(new { error = "ValidationError", message = "Origin coordinates are out of valid range." });
        }

        int providerUserId = _currentUser.RequireUserId();

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        const string sql = """
            IF OBJECT_ID(N'dbo.JobDestinationSnapshots', N'U') IS NOT NULL
            BEGIN
                SELECT
                    j.job_id AS JobId,
                    j.status AS JobStatus,
                    ps.provider_user_id AS ProviderUserId,
                    CAST(pp.latitude AS FLOAT) AS ProviderLat,
                    CAST(pp.longitude AS FLOAT) AS ProviderLng,
                    COALESCE(CAST(s.latitude AS FLOAT), CAST(r.latitude AS FLOAT)) AS DestLat,
                    COALESCE(CAST(s.longitude AS FLOAT), CAST(r.longitude AS FLOAT)) AS DestLng,
                    COALESCE(s.location_label, r.location_label) AS DestLabel,
                    COALESCE(s.address_text, r.address_text) AS DestAddress,
                    COALESCE(s.confirmed_at_utc, j.created_at) AS ConfirmedAtUtc
                FROM Jobs j
                INNER JOIN ServiceRequests r ON r.request_id = j.request_id
                INNER JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                INNER JOIN ProviderProfiles pp ON pp.user_id = ps.provider_user_id
                LEFT JOIN JobDestinationSnapshots s ON s.job_id = j.job_id
                WHERE j.job_id = @JobId;
            END
            ELSE
            BEGIN
                SELECT
                    j.job_id AS JobId,
                    j.status AS JobStatus,
                    ps.provider_user_id AS ProviderUserId,
                    CAST(pp.latitude AS FLOAT) AS ProviderLat,
                    CAST(pp.longitude AS FLOAT) AS ProviderLng,
                    CAST(r.latitude AS FLOAT) AS DestLat,
                    CAST(r.longitude AS FLOAT) AS DestLng,
                    r.location_label AS DestLabel,
                    r.address_text AS DestAddress,
                    j.created_at AS ConfirmedAtUtc
                FROM Jobs j
                INNER JOIN ServiceRequests r ON r.request_id = j.request_id
                INNER JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
                INNER JOIN ProviderProfiles pp ON pp.user_id = ps.provider_user_id
                WHERE j.job_id = @JobId;
            END
            """;

        var row = await conn.QuerySingleOrDefaultAsync<JobDirectionsRow>(
            new CommandDefinition(sql, new { JobId = jobId }, cancellationToken: ct));

        if (row == null)
        {
            return NotFound(new { error = "NotFound", message = $"Job #{jobId} was not found." });
        }

        if (row.ProviderUserId != providerUserId)
        {
            return StatusCode(403, new { error = "Forbidden", message = "Only the assigned provider can view job directions." });
        }

        if (row.JobStatus is not ("Accepted" or "InProgress"))
        {
            return BadRequest(new { error = "InvalidJobState", message = $"Directions are only available for Accepted or InProgress jobs (current: {row.JobStatus})." });
        }

        double effectiveLat = originLat ?? row.ProviderLat;
        double effectiveLng = originLng ?? row.ProviderLng;
        string originSource = originLat.HasValue ? "BrowserGPS" : "ProviderProfileFallback";

        var route = await _routingService.GetDirectionsAsync(
            effectiveLat,
            effectiveLng,
            originSource,
            row.DestLat,
            row.DestLng,
            row.DestLabel,
            row.DestAddress,
            DateTime.SpecifyKind(row.ConfirmedAtUtc, DateTimeKind.Utc),
            ct);

        return Ok(route);
    }

    private sealed class JobDirectionsRow
    {
        public int JobId { get; set; }
        public string JobStatus { get; set; } = string.Empty;
        public int ProviderUserId { get; set; }
        public double ProviderLat { get; set; }
        public double ProviderLng { get; set; }
        public double DestLat { get; set; }
        public double DestLng { get; set; }
        public string? DestLabel { get; set; }
        public string? DestAddress { get; set; }
        public DateTime ConfirmedAtUtc { get; set; }
    }
}
