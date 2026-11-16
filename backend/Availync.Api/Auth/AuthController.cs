using System.Security.Claims;
using System.Text;
using Availync.Identity;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Availync.Data;

namespace Availync.Api.Auth;

[ApiController]
[Route("api/auth")]
[EnableRateLimiting("AuthEndpoints")]
public sealed class AuthController(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signInManager,
    IAntiforgery antiforgery,
    IEmailSender emailSender,
    IProviderProfileRepository profiles,
    ConfirmationCooldown confirmationCooldown,
    IConfiguration configuration) : ControllerBase
{
    private const string GenericRegistrationMessage =
        "If registration can be completed, instructions will be sent to the supplied email address.";

    private const string GenericLoginError =
        "The supplied email or password is incorrect, or the account is unavailable.";

    [HttpGet("csrf")]
    [AllowAnonymous]
    public IActionResult GetCsrfToken()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);

        return Ok(new
        {
            requestToken = tokens.RequestToken,
            headerName = tokens.HeaderName
        });
    }

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register(
        RegisterRequest request,
        CancellationToken cancellationToken)
    {
        if (!request.AcceptTerms)
        {
            return BadRequest(new
            {
                message = "You must accept the terms before registering."
            });
        }

        if (request.Password != request.ConfirmPassword)
        {
            return BadRequest(new
            {
                message = "The passwords do not match."
            });
        }

        string email = request.Email.Trim();

        if (string.IsNullOrWhiteSpace(email))
            return BadRequest();

        var existing = await users.FindByEmailAsync(email);

        // Avoid revealing whether an email is already registered.
        if (existing is not null)
        {
            return Accepted(new
            {
                message = GenericRegistrationMessage
            });
        }

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            DisplayName = request.DisplayName.Trim(),
            IsActive = true,
            EmailConfirmed = false,
            CreatedAtUtc = DateTime.UtcNow,
            TermsAcceptedAtUtc = DateTime.UtcNow
        };

        var result = await users.CreateAsync(user, request.Password);

        if (!result.Succeeded)
        {
            // Keep the public response generic.
            return Accepted(new
            {
                message = GenericRegistrationMessage
            });
        }

        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        var encodedToken = EncodeToken(token);

        string baseUrl =
            configuration["Frontend:BaseUrl"]?.TrimEnd('/')
            ?? throw new InvalidOperationException(
                "Frontend:BaseUrl is not configured.");

        string confirmationLink =
            $"{baseUrl}/verify-email" +
            $"?userId={Uri.EscapeDataString(user.Id.ToString())}" +
            $"&token={Uri.EscapeDataString(encodedToken)}";

        try
        {
            await emailSender.SendConfirmationEmailAsync(
                email,
                user.DisplayName ?? email,
                confirmationLink,
                cancellationToken);
        }
        catch
        {
            // The account exists, but the confirmation message could
            // not be delivered. Do not expose internal email errors.
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Confirmation email could not be sent.");
        }

        return Accepted(new
        {
            message = GenericRegistrationMessage
        });
    }

    [HttpPost("confirm-email")]
    [AllowAnonymous]
    public async Task<IActionResult> ConfirmEmail(
        ConfirmEmailRequest request)
    {
        if (!int.TryParse(request.UserId, out int userId))
            return BadRequest(new { message = "Invalid confirmation request." });

        var user = await users.FindByIdAsync(userId.ToString());

        if (user is null)
            return BadRequest(new { message = "Invalid confirmation request." });

        string token;

        try
        {
            token = DecodeToken(request.Token);
        }
        catch (FormatException)
        {
            return BadRequest(new { message = "Invalid confirmation request." });
        }

        var result = await users.ConfirmEmailAsync(user, token);

        if (!result.Succeeded)
        {
            return BadRequest(new
            {
                message = "The confirmation link is invalid or has expired."
            });
        }

        return Ok(new
        {
            message = "Email confirmed successfully."
        });
    }

    [HttpPost("resend-confirmation")]
    [AllowAnonymous]
    public async Task<IActionResult> ResendConfirmation(
        ResendConfirmationRequest request,
        CancellationToken cancellationToken)
    {
        string email = request.Email.Trim();

        var genericResponse = Accepted(new
        {
            message = "If the account requires confirmation, instructions will be sent."
        });

        var user = await users.FindByEmailAsync(email);

        if (user is null || user.EmailConfirmed || !user.IsActive)
            return genericResponse;

        if (!confirmationCooldown.TryAcquire(
            email.ToUpperInvariant(),
            DateTimeOffset.UtcNow))
        {
            return genericResponse;
        }

        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        var encodedToken = EncodeToken(token);

        string baseUrl =
            configuration["Frontend:BaseUrl"]?.TrimEnd('/')
            ?? throw new InvalidOperationException(
                "Frontend:BaseUrl is not configured.");

        string confirmationLink =
            $"{baseUrl}/verify-email" +
            $"?userId={Uri.EscapeDataString(user.Id.ToString())}" +
            $"&token={Uri.EscapeDataString(encodedToken)}";

        try
        {
            await emailSender.SendConfirmationEmailAsync(
                email,
                user.DisplayName ?? email,
                confirmationLink,
                cancellationToken);
        }
        catch
        {
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Confirmation email could not be sent.");
        }

        return genericResponse;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        string email = request.Email.Trim();

        var user = await users.FindByEmailAsync(email);

        if (user is null || !user.IsActive || !user.EmailConfirmed)
            return Unauthorized(new { message = GenericLoginError });

        var result = await signInManager.CheckPasswordSignInAsync(
            user,
            request.Password,
            lockoutOnFailure: true);

        if (!result.Succeeded)
            return Unauthorized(new { message = GenericLoginError });

        await signInManager.SignInAsync(
            user,
            isPersistent: request.RememberMe);

        return Ok(new
        {
            message = "Login successful."
        });
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();

        return Ok(new
        {
            message = "Logged out successfully."
        });
    }

    [HttpGet("me")]
    [Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
    public async Task<IActionResult> Me()
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (!int.TryParse(id, out int userId))
            return Unauthorized();

        var user = await users.FindByIdAsync(userId.ToString());

        if (user is null)
            return Unauthorized();

        var roles = await users.GetRolesAsync(user);

        bool hasProviderProfile =
            await profiles.HasProviderProfileAsync(userId);

        return Ok(new
        {
            id = user.Id,
            displayName = user.DisplayName,
            email = user.Email,
            roles,
            hasProviderProfile
        });
    }

    private static string EncodeToken(string token)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(token))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static string DecodeToken(string token)
    {
        string normalized = token
            .Replace('-', '+')
            .Replace('_', '/');

        normalized = normalized.PadRight(
            normalized.Length + (4 - normalized.Length % 4) % 4,
            '=');

        return Encoding.UTF8.GetString(
            Convert.FromBase64String(normalized));
    }
}

public sealed record RegisterRequest(
    string DisplayName,
    string Email,
    string Password,
    string ConfirmPassword,
    bool AcceptTerms);

public sealed record LoginRequest(
    string Email,
    string Password,
    bool RememberMe = false);

public sealed record ConfirmEmailRequest(
    string UserId,
    string Token);

public sealed record ResendConfirmationRequest(
    string Email);