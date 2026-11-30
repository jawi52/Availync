using Availync.Data.Catalogue;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/providers")]
public sealed class PublicProvidersController(
    IPublicProviderProfileRepository repository)
    : ControllerBase
{
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetProvider(
        int id,
        CancellationToken cancellationToken)
    {
        if (id <= 0)
        {
            return BadRequest(new
            {
                error = "Provider ID must be greater than zero."
            });
        }

        var profile = await repository.GetPublicProfileAsync(
            id,
            cancellationToken);

        if (profile is null)
        {
            return NotFound(new
            {
                error = "Provider profile not found."
            });
        }

        return Ok(profile);
    }
}
