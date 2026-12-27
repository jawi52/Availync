using Availync.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Search;

[ApiController]
[Route("api/search/engine")]
public sealed class SearchEngineAdminController : ControllerBase
{
    private readonly EngineHost _host;

    public SearchEngineAdminController(
        EngineHost host)
    {
        _host = host;
    }

    [HttpGet("health")]
    [AllowAnonymous]
    public IActionResult Health()
    {
        return Ok(new
        {
            ready = _host.IsReady,
            activeProviderCount = _host.ProviderCount,
            categoryCount = _host.CategoryCount,
            skillCount = _host.SkillCount
        });
    }

    [HttpGet("indexed-providers")]
    [Authorize(Policy = AuthPolicies.Admin)]
    public IActionResult IndexedProviders()
    {
        var providers = _host.GetIndexedProviders();
        return Ok(new
        {
            ready = _host.IsReady,
            activeProviderCount = _host.ProviderCount,
            categoryCount = _host.CategoryCount,
            skillCount = _host.SkillCount,
            providers
        });
    }

    [HttpPost("rebuild")]
    [Authorize(Policy = AuthPolicies.Admin)]
    public async Task<IActionResult> Rebuild(
        CancellationToken cancellationToken)
    {
        await _host.RebuildAsync(cancellationToken);

        return Ok(new
        {
            rebuilt = true,
            activeProviderCount = _host.ProviderCount
        });
    }
}
