using Availync.Api.Extensions;
using Availync.Data.Locations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/locations")]
[AllowAnonymous]
[EnableRateLimiting(AuthExtensions.PublicSearchRateLimitPolicy)]
public sealed class LocationsController : ControllerBase
{
    private readonly ILocationRepository _locations;

    public LocationsController(ILocationRepository locations)
    {
        _locations = locations ?? throw new ArgumentNullException(nameof(locations));
    }

    [HttpGet("countries")]
    public async Task<IActionResult> GetCountries(CancellationToken ct = default)
        => Ok(await _locations.GetByTypeAsync("Country", ct: ct));

    [HttpGet("provinces")]
    public async Task<IActionResult> GetProvinces(CancellationToken ct = default)
        => Ok(await _locations.GetByTypeAsync("Province", ct: ct));

    [HttpGet("districts")]
    public async Task<IActionResult> GetDistricts([FromQuery] string? province = null, CancellationToken ct = default)
        => Ok(await _locations.GetByTypeAsync("District", province: province, ct: ct));

    [HttpGet("cities")]
    public async Task<IActionResult> GetCities(
        [FromQuery] string? province = null,
        [FromQuery] string? district = null,
        CancellationToken ct = default)
        => Ok(await _locations.GetByTypeAsync("City", province: province, district: district, ct: ct));

    [HttpGet("areas")]
    public async Task<IActionResult> GetAreas(
        [FromQuery] string? city = null,
        [FromQuery] int? parentId = null,
        CancellationToken ct = default)
    {
        var areas = await _locations.GetByTypeAsync("ServiceArea", city: city, parentId: parentId, ct: ct);
        if (areas.Count == 0 && !string.IsNullOrWhiteSpace(city))
        {
            areas = await _locations.GetByTypeAsync("Locality", city: city, parentId: parentId, ct: ct);
        }
        return Ok(areas);
    }

    [HttpGet("search")]
    public async Task<IActionResult> Search(
        [FromQuery] string q,
        [FromQuery] string? type = null,
        [FromQuery] int limit = 20,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return BadRequest(new { error = "ValidationError", message = "Search query 'q' is required." });
        }
        return Ok(await _locations.SearchAsync(q, type, limit, ct));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetDetail(int id, CancellationToken ct = default)
    {
        var loc = await _locations.GetByIdAsync(id, ct);
        return loc == null ? NotFound(new { error = "NotFound", message = $"Location #{id} not found." }) : Ok(loc);
    }

    [HttpGet("reverse")]
    public async Task<IActionResult> Reverse([FromQuery] double lat, [FromQuery] double lng, CancellationToken ct = default)
    {
        try
        {
            var loc = await _locations.ReverseLookupAsync(lat, lng, ct);
            return loc == null ? NotFound(new { error = "NotFound", message = "No matching location found." }) : Ok(loc);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = "ValidationError", message = ex.Message });
        }
    }

    [HttpGet("metadata")]
    public async Task<IActionResult> GetMetadata(CancellationToken ct = default)
        => Ok(await _locations.GetMetadataAsync(ct));
}

// Serves rate-limited Pakistan location hierarchy lookups, search, reverse geocoding, and metadata.
