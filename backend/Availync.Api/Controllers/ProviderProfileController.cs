using Availync.Api.Auth;
using Availync.Api.Contracts;
using Availync.Api.Services;
using Availync.Data.Catalogue;
using Availync.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/provider/profile")]
[Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
public sealed class ProviderProfileController(
    ICurrentUser currentUser,
    IProviderCatalogueRepository repository,
    IProviderIndexRefresher indexRefresher,
    UserManager<ApplicationUser> users)
    : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetMyProfile(
        CancellationToken cancellationToken)
    {
        int providerUserId = currentUser.RequireUserId();

        var profile = await repository.GetProfileAsync(
            providerUserId,
            cancellationToken);

        return profile is null
            ? NotFound(new { error = "Provider profile has not been created." })
            : Ok(profile);
    }

    [HttpPut]
    public async Task<IActionResult> SaveProfile(
        [FromBody] ProviderProfileRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Bio?.Length > 1000)
            return BadRequest(new { error = "Bio cannot exceed 1000 characters." });

        if (request.ClaimedExperienceYears is < 0 or > 80)
            return BadRequest(new { error = "Claimed experience must be between 0 and 80 years." });

        if (request.ServiceRadiusKm <= 0 || request.ServiceRadiusKm > 200)
            return BadRequest(new { error = "Service radius must be greater than 0 and at most 200 km." });

        bool hasArea = request.AreaId.HasValue;
        bool hasLatitude = request.Latitude.HasValue;
        bool hasLongitude = request.Longitude.HasValue;

        if (hasArea && (hasLatitude || hasLongitude))
            return BadRequest(new { error = "Provide either an area ID or coordinates, not both." });

        if (!hasArea && (!hasLatitude || !hasLongitude))
            return BadRequest(new { error = "Provide an area ID or both latitude and longitude." });

        if (request.AreaId is <= 0)
            return BadRequest(new { error = "Area ID must be greater than zero." });

        if (request.Latitude is < -90 or > 90)
            return BadRequest(new { error = "Latitude must be between -90 and 90." });

        if (request.Longitude is < -180 or > 180)
            return BadRequest(new { error = "Longitude must be between -180 and 180." });

        if (request.AddressText?.Length > 300)
            return BadRequest(new { error = "Address text cannot exceed 300 characters." });

        var model = new ProviderProfileWriteModel(
            request.Bio,
            request.ClaimedExperienceYears,
            request.AreaId,
            request.AddressText,
            request.Latitude,
            request.Longitude,
            request.ServiceRadiusKm);

        try
        {
            int providerUserId = currentUser.RequireUserId();

            var status = await repository.SaveProfileAsync(
                providerUserId,
                model,
                cancellationToken);

            // The Provider role is informational; active-profile authorization is still
            // independently enforced against the database by the Provider policy.
            var account = await users.FindByIdAsync(providerUserId.ToString());
            if (account is not null && !await users.IsInRoleAsync(account, "Provider"))
            {
                var roleResult = await users.AddToRoleAsync(account, "Provider");
                if (!roleResult.Succeeded)
                    return Problem(statusCode: StatusCodes.Status500InternalServerError,
                        title: "The provider profile was saved, but role synchronization failed.");
            }

            // Refresh only after the repository has committed its transaction.
            await indexRefresher.RefreshProviderAsync(providerUserId);

            return Ok(new
            {
                message = "Provider profile saved successfully.",
                profileStatus = status
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}