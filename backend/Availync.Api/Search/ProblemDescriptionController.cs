using Availync.Data.Catalogue;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Search;

[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/search/describe")]
[AllowAnonymous]
public sealed class ProblemDescriptionController(
    ICatalogueNameRepository catalogue) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> DescribeProblem(
        [FromBody] DescribeProblemRequest? request,
        CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Description))
        {
            return BadRequest(new
            {
                message = "Describe the service problem before requesting category suggestions."
            });
        }

        var description = request.Description.Trim();
        if (description.Length < 5 || description.Length > 1000)
        {
            return BadRequest(new
            {
                message = "Description must contain between 5 and 1000 characters."
            });
        }

        var categories = await catalogue.GetActiveCategoriesAsync(cancellationToken);
        var skillTasks = categories.Select(async category => new
        {
            category.Id,
            Skills = await catalogue.GetActiveSkillsForCategoryAsync(
                category.Id,
                cancellationToken)
        });

        var categorySkills = await Task.WhenAll(skillTasks);
        var skillsByCategory = categorySkills.ToDictionary(
            item => item.Id,
            item => item.Skills);

        var suggestions = ProblemDescriptionMatcher.Suggest(
            description,
            categories,
            skillsByCategory);

        return Ok(new
        {
            description,
            suggestions,
            nextStep = "Choose the most relevant category, then use the normal provider search and request flow.",
            matchingNote = "Suggestions use exact catalogue keyword overlap. They are not an AI diagnosis and may not identify every suitable service."
        });
    }
}

public sealed record DescribeProblemRequest(string Description);
