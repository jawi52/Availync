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

    [HttpGet("db")]
    public async Task<IActionResult> CheckDb()
    {
        try
        {
            await using var conn = _factory.Create();
            var result = await conn.ExecuteScalarAsync<int>("SELECT 1");
            return Ok(new { database = "connected", result });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { database = "failed", error = ex.Message });
        }
    }
}