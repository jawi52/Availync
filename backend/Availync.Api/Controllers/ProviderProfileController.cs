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
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser>? signInManager = null)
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

            var account = await users.FindByIdAsync(providerUserId.ToString());
            if (account is null || !account.IsActive || !account.EmailConfirmed)
                return Unauthorized(new { error = "Your account is not eligible to manage a provider profile." });

            if (await users.IsInRoleAsync(account, "Admin"))
                return StatusCode(StatusCodes.Status403Forbidden, new { error = "Administrator accounts cannot create or modify provider profiles." });

            var existingProfile = await repository.GetProfileAsync(providerUserId, cancellationToken);
            if (existingProfile is not null &&
                string.Equals(existingProfile.ProfileStatus, "Suspended", StringComparison.OrdinalIgnoreCase))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { error = "Suspended provider profiles cannot be modified." });
            }

            var status = await repository.SaveProfileAsync(
                providerUserId,
                model,
                cancellationToken);

            if (!await users.IsInRoleAsync(account, "Provider"))
            {
                var roleResult = await users.AddToRoleAsync(account, "Provider");
                if (!roleResult.Succeeded)
                    return Problem(statusCode: StatusCodes.Status500InternalServerError,
                        title: "The provider profile was saved, but role synchronization failed.");

                if (signInManager is not null)
                    await signInManager.RefreshSignInAsync(account);
            }

            await indexRefresher.RefreshProviderAsync(providerUserId);

            return Ok(new
            {
                message = "Provider profile saved successfully.",
                profileStatus = status
            });
        }
        catch (InvalidOperationException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}

// Reads and updates provider profiles while blocking administrator accounts and suspended profiles.
