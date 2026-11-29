using System.Security.Claims;
using Availync.Data;
using Availync.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Availync.Api.Auth;

[ApiController]
[Route("api/auth")]
[EnableRateLimiting("AuthEndpoints")]
public sealed class AuthController(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signInManager,
    IProviderProfileRepository profiles,
    IConfiguration configuration,
    IHostEnvironment environment) : ControllerBase
{
    [HttpGet("google/start")]
    [AllowAnonymous]
    public IActionResult StartGoogleLogin([FromQuery] string returnOrigin)
    {
        if (!GoogleIsConfigured())
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "google_auth_not_configured" });
        var allowedOrigins = configuration.GetSection("Frontend:AllowedOrigins").Get<string[]>()
            ?? (environment.IsDevelopment() ? new[] { "http://localhost:5173" } : Array.Empty<string>());
        if (string.IsNullOrWhiteSpace(returnOrigin) || !allowedOrigins.Contains(returnOrigin, StringComparer.OrdinalIgnoreCase))
            return BadRequest(new { error = "invalid_return_origin", message = "This application address is not allowed to receive the sign-in response." });
        var properties = new AuthenticationProperties { RedirectUri = Url.ActionLink(nameof(GoogleCallback)) };
        properties.Items["availync:terms-accepted"] = "true";
        properties.Items["availync:return-origin"] = returnOrigin;
        return Challenge(properties, GoogleDefaults.AuthenticationScheme);
    }

    [HttpPost("google")]
    public IActionResult GoogleLogin([FromBody] GoogleAuthRequest request)
    {
        if (request is null || !request.AcceptTerms)
            return BadRequest(new { error = "terms_required" });
        if (!GoogleIsConfigured())
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "google_auth_not_configured" });
        var returnOrigin = request.ReturnOrigin;
        var allowedOrigins = configuration.GetSection("Frontend:AllowedOrigins").Get<string[]>()
            ?? (environment.IsDevelopment() ? new[] { "http://localhost:5173" } : Array.Empty<string>());
        if (string.IsNullOrWhiteSpace(returnOrigin) || !allowedOrigins.Contains(returnOrigin, StringComparer.OrdinalIgnoreCase))
            return BadRequest(new { error = "invalid_return_origin", message = "This application address is not allowed to receive the sign-in response." });

        var properties = new AuthenticationProperties
        {
            RedirectUri = Url.ActionLink(nameof(GoogleCallback))
        };
        properties.Items["availync:terms-accepted"] = "true";
        properties.Items["availync:return-origin"] = returnOrigin;
        return Challenge(properties, "Google");
    }

    [HttpGet("google-callback")]
    [AllowAnonymous]
    public async Task<IActionResult> GoogleCallback()
    {
        var externalTicketForOrigin = await HttpContext.AuthenticateAsync(IdentityConstants.ExternalScheme);
        string? requestedOrigin = null;
        if (externalTicketForOrigin.Properties is { } originProperties &&
            originProperties.Items.TryGetValue("availync:return-origin", out var originFromState))
        {
            requestedOrigin = originFromState;
        }
        string? configuredFrontend = requestedOrigin ?? configuration["Frontend:BaseUrl"];
        if (string.IsNullOrWhiteSpace(configuredFrontend) && environment.IsDevelopment())
            configuredFrontend = "http://localhost:5173";
        var allowedReturnOrigins = configuration.GetSection("Frontend:AllowedOrigins").Get<string[]>()
            ?? (environment.IsDevelopment() ? new[] { "http://localhost:5173" } : Array.Empty<string>());
        if (configuredFrontend is not null && !allowedReturnOrigins.Contains(configuredFrontend, StringComparer.OrdinalIgnoreCase))
            configuredFrontend = null;
        if (!Uri.TryCreate(configuredFrontend, UriKind.Absolute, out var frontendUri) ||
            (frontendUri.Scheme != Uri.UriSchemeHttps && frontendUri.Scheme != Uri.UriSchemeHttp) ||
            (frontendUri.Scheme != Uri.UriSchemeHttps && !environment.IsDevelopment()) ||
            !string.IsNullOrEmpty(frontendUri.UserInfo))
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Frontend redirect configuration is invalid.");
        }
        string frontend = frontendUri.ToString().TrimEnd('/');
        var info = await signInManager.GetExternalLoginInfoAsync();
        var externalTicket = await HttpContext.AuthenticateAsync(IdentityConstants.ExternalScheme);
        bool oauthTermsAccepted = externalTicket.Properties?.Items.TryGetValue("availync:terms-accepted", out var consentValue) == true && string.Equals(consentValue, "true", StringComparison.Ordinal);
        if (info is null)
            return Redirect($"{frontend}/auth/callback?status=google_auth_failed");

        var linkedUser = await users.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
        if (linkedUser is not null)
        {
            if (!linkedUser.IsActive || !linkedUser.EmailConfirmed)
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Redirect($"{frontend}/auth/callback?status=account_unavailable");
            }

            if (linkedUser.TermsAcceptedAtUtc is null)
            {
                if (!oauthTermsAccepted)
                {
                    await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return Redirect($"{frontend}/auth/callback?status=terms_required");
                }
                linkedUser.TermsAcceptedAtUtc = DateTime.UtcNow;
                var termsUpdate = await users.UpdateAsync(linkedUser);
                if (!termsUpdate.Succeeded)
                {
                    await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return Redirect($"{frontend}/auth/callback?status=account_update_failed");
                }
            }
            await signInManager.SignInAsync(linkedUser, isPersistent: true);
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return Redirect($"{frontend}/auth/callback?status=success");
        }

        string? email = info.Principal.FindFirstValue(ClaimTypes.Email);
        string? verifiedClaim = info.Principal.FindFirstValue("google_email_verified")
            ?? info.Principal.FindFirstValue("google_verified_email_v2");
        bool emailVerified = string.Equals(verifiedClaim, "true", StringComparison.OrdinalIgnoreCase);
        string? hostedDomain = info.Principal.FindFirstValue("google_hosted_domain");
        string emailDomain = email?.Split('@').LastOrDefault() ?? string.Empty;
        bool GoogleIsAuthoritativeForEmail =
            emailDomain.Equals("gmail.com", StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(hostedDomain) &&
             emailDomain.Equals(hostedDomain, StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrWhiteSpace(email) || email.Length > 256 ||
            !emailVerified || !GoogleIsAuthoritativeForEmail)
        {
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return Redirect($"{frontend}/auth/callback?status=google_email_not_verified");
        }

        // Never silently link ordinary existing accounts. The configured admin
        // allow-list is the only exception, allowing an explicitly provisioned admin to move to Google.
        var existingEmailUser = await users.FindByEmailAsync(email);
        bool isAllowlistedAdmin = string.Equals(
            email, configuration["AdminSeed:Email"]?.Trim(), StringComparison.OrdinalIgnoreCase);
        if (existingEmailUser is not null)
        {
            if (!isAllowlistedAdmin)
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Redirect($"{frontend}/auth/callback?status=account_exists_link_required");
            }
            if (!existingEmailUser.IsActive || !existingEmailUser.EmailConfirmed)
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Redirect($"{frontend}/auth/callback?status=account_unavailable");
            }
            if (!oauthTermsAccepted && existingEmailUser.TermsAcceptedAtUtc is null)
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Redirect($"{frontend}/auth/callback?status=terms_required");
            }
            if (!await users.IsInRoleAsync(existingEmailUser, "Admin"))
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Redirect($"{frontend}/auth/callback?status=admin_account_not_provisioned");
            }
            var adminLoginResult = await users.AddLoginAsync(existingEmailUser,
                new UserLoginInfo(info.LoginProvider, info.ProviderKey, info.ProviderDisplayName));
            if (!adminLoginResult.Succeeded)
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Redirect($"{frontend}/auth/callback?status=account_link_failed");
            }
            if (existingEmailUser.TermsAcceptedAtUtc is null)
            {
                existingEmailUser.TermsAcceptedAtUtc = DateTime.UtcNow;
                var termsUpdate = await users.UpdateAsync(existingEmailUser);
                if (!termsUpdate.Succeeded)
                {
                    await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return Redirect($"{frontend}/auth/callback?status=account_update_failed");
                }
            }
            await signInManager.SignInAsync(existingEmailUser, isPersistent: true);
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return Redirect($"{frontend}/auth/callback?status=success");
        }

        if (!oauthTermsAccepted)
        {
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return Redirect($"{frontend}/auth/callback?status=terms_required");
        }

        string displayName = info.Principal.FindFirstValue(ClaimTypes.Name)?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = email.Split('@')[0];
        if (displayName.Length > 100) displayName = displayName[..100];
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = displayName,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
            TermsAcceptedAtUtc = DateTime.UtcNow,
            AvatarUrl = GetSafeAvatarUrl(info.Principal.FindFirstValue("picture"))
        };

        var created = await users.CreateAsync(user);
        if (!created.Succeeded)
        {
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return Redirect($"{frontend}/auth/callback?status=account_creation_failed");
        }

        var linked = await users.AddLoginAsync(user,
            new UserLoginInfo(info.LoginProvider, info.ProviderKey, info.ProviderDisplayName));
        if (!linked.Succeeded)
        {
            await users.DeleteAsync(user);
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return Redirect($"{frontend}/auth/callback?status=account_link_failed");
        }

        string assignedRole = "Customer";
        var assigned = await users.AddToRoleAsync(user, assignedRole);
        if (!assigned.Succeeded)
        {
            await users.RemoveLoginAsync(user, info.LoginProvider, info.ProviderKey);
            await users.DeleteAsync(user);
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return Redirect($"{frontend}/auth/callback?status=role_assignment_failed");
        }

        await signInManager.SignInAsync(user, isPersistent: true);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        return Redirect($"{frontend}/auth/callback?status=success");
    }

    [HttpGet("csrf")]
    [AllowAnonymous]
    public IActionResult GetCsrfToken([FromServices] Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { requestToken = tokens.RequestToken, headerName = tokens.HeaderName });
    }

    [HttpGet("me")]
    [Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
    public async Task<IActionResult> Me()
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(id, out int userId)) return Unauthorized();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || !user.EmailConfirmed) return Unauthorized();
        var roles = await users.GetRolesAsync(user);
        bool hasProviderProfile = await profiles.HasProviderProfileAsync(userId);
        return Ok(new { id = user.Id, displayName = user.DisplayName, email = user.Email, roles, hasProviderProfile });
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return Ok(new { message = "Logged out successfully." });
    }

    // Email/password registration and login are enabled in Development for local testing;
    // Production uses Google sign-in exclusively.
    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] DevRegisterRequest? request)
    {
        if (!environment.IsDevelopment())
        {
            return StatusCode(StatusCodes.Status410Gone,
                new { message = "Email-based authentication is disabled. Use Google sign-in." });
        }

        if (request is null || !request.AcceptTerms)
            return BadRequest(new { error = "Please accept the terms before registering." });
        if (string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Trim().Length > 100)
            return BadRequest(new { error = "Display name is required (max 100 characters)." });
        if (string.IsNullOrWhiteSpace(request.Email) || request.Email.Trim().Length > 256)
            return BadRequest(new { error = "A valid email address is required." });
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 10)
            return BadRequest(new { error = "Password must be at least 10 characters long." });
        if (request.Password != request.ConfirmPassword)
            return BadRequest(new { error = "Passwords do not match." });

        var email = request.Email.Trim();
        if (await users.FindByEmailAsync(email) is not null)
            return Conflict(new { error = "An account with this email already exists." });

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = request.DisplayName.Trim(),
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
            TermsAcceptedAtUtc = DateTime.UtcNow,
        };

        var created = await users.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            return BadRequest(new { error = string.Join(" ", created.Errors.Select(e => e.Description)) });
        }

        await users.AddToRoleAsync(user, "Customer");
        await signInManager.SignInAsync(user, isPersistent: false);

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = user.Id,
            displayName = user.DisplayName,
            email = user.Email,
            message = "Account created and signed in."
        });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] DevLoginRequest? request)
    {
        if (!environment.IsDevelopment())
        {
            return StatusCode(StatusCodes.Status410Gone,
                new { message = "Email-based authentication is disabled. Use Google sign-in." });
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
            return BadRequest(new { error = "Email and password are required." });

        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive || !user.EmailConfirmed)
            return Unauthorized(new { error = "Invalid email or password." });

        var result = await signInManager.PasswordSignInAsync(
            user,
            request.Password,
            isPersistent: request.RememberMe,
            lockoutOnFailure: true);

        if (!result.Succeeded)
            return Unauthorized(new { error = result.IsLockedOut ? "Account temporarily locked. Try again later." : "Invalid email or password." });

        return Ok(new { message = "Signed in successfully." });
    }

    [HttpPost("confirm-email"), HttpPost("resend-confirmation")]
    [AllowAnonymous]
    public IActionResult EmailAuthenticationDisabled() => StatusCode(StatusCodes.Status410Gone,
        new { message = "Email-based authentication is disabled. Use Google sign-in." });

    private static string? GetSafeAvatarUrl(string? value) =>
        value is { Length: <= 500 } && Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps ? uri.ToString() : null;

    private bool GoogleIsConfigured() =>
        !string.IsNullOrWhiteSpace(configuration["Authentication:Google:ClientId"]) &&
        !string.IsNullOrWhiteSpace(configuration["Authentication:Google:ClientSecret"]);

    public sealed record GoogleAuthRequest(bool AcceptTerms, string? ReturnOrigin = null);
    public sealed record DevRegisterRequest(string DisplayName, string Email, string Password, string ConfirmPassword, bool AcceptTerms);
    public sealed record DevLoginRequest(string Email, string Password, bool RememberMe = false);
}
