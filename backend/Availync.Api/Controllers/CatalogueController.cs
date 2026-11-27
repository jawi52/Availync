
using Availync.Data.Catalogue;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/catalogue")]
public sealed class CatalogueController(
    ICatalogueNameRepository catalogueRepository)
    : ControllerBase
{
    [HttpGet("categories")]
    public async Task<IActionResult> GetCategories(
        CancellationToken cancellationToken)
    {
        var categories =
            await catalogueRepository.GetActiveCategoriesAsync(
                cancellationToken);

        return Ok(categories);
    }

    [HttpGet("categories/{id:int}/skills")]
    public async Task<IActionResult> GetCategorySkills(
        int id,
        CancellationToken cancellationToken)
    {
        if (id <= 0)
        {
            return BadRequest(new
            {
                error = "Category ID must be greater than zero."
            });
        }

        var skills =
            await catalogueRepository.GetActiveSkillsForCategoryAsync(
                id,
                cancellationToken);

        return Ok(skills);
    }

    [HttpGet("areas")]
    public async Task<IActionResult> GetAreas(
        CancellationToken cancellationToken)
    {
        var areas =
            await catalogueRepository.GetActiveAreasAsync(
                cancellationToken);

        return Ok(areas);
    }
}
