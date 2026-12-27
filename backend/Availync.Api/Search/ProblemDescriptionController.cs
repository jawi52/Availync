using Availync.Api.Extensions;
using Availync.Data.Catalogue;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Availync.Api.Search;

[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/search/describe")]
[AllowAnonymous]
[EnableRateLimiting(AuthExtensions.PublicSearchRateLimitPolicy)]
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
        var skillsByCategory = await catalogue.GetActiveSkillsByCategoryAsync(cancellationToken);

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

// Suggests matching service categories from a problem description using a single batched catalogue skill query.
