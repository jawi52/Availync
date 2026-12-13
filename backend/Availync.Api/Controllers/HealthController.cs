using Availync.Data;
using Dapper;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class HealthController : ControllerBase
{
    private readonly SqlConnectionFactory _factory;
    public HealthController(SqlConnectionFactory factory) => _factory = factory;

    [HttpGet("live")]
    public IActionResult Live() => Ok(new { status = "ok", timestampUtc = DateTimeOffset.UtcNow });

    [HttpGet("db")]
    public async Task<IActionResult> CheckDb()
    {
        try
        {
            await using var conn = _factory.Create();
            var result = await conn.ExecuteScalarAsync<int>("SELECT 1");
            return Ok(new { database = "connected", result });
        }
        catch (Exception)
        {
            return StatusCode(503, new { database = "unavailable" });
        }
    }
}
