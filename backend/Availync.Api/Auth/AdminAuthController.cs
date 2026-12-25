using System.Security.Claims;
using System.Text;
using Availync.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using QRCoder;

namespace Availync.Api.Auth;

[ApiController]
[Route("api/admin/auth")]
[EnableRateLimiting("AuthEndpoints")]
public sealed class AdminAuthController(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signInManager,
    IDataProtectionProvider dataProtection,
    IAdminAuditService auditService) : ControllerBase
{
    private readonly ITimeLimitedDataProtector _setupProtector =
        dataProtection.CreateProtector(AuthConstants.MfaSetupPurpose).ToTimeLimitedDataProtector();

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] AdminLoginRequest? request, CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
            return BadRequest(new { error = "Email and password are required." });

        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive || !user.EmailConfirmed)
            return Unauthorized(new { error = "Invalid administrator credentials." });

        var passwordCheck = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (passwordCheck.IsLockedOut)
            return Unauthorized(new { error = "Account temporarily locked due to failed attempts. Try again later." });

        if (!passwordCheck.Succeeded)
            return Unauthorized(new { error = "Invalid administrator credentials." });

        if (!await users.IsInRoleAsync(user, "Admin"))
        {
            await auditService.LogAsync(user.Id, "AdminLoginRejected", "User", user.Id,
                "Non-admin account attempted to sign in via /api/admin/auth/login.", ct);
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = "forbidden_not_admin",
                message = "Administrator privileges are required to access the admin portal."
            });
        }

        if (!await users.GetTwoFactorEnabledAsync(user))
        {
            var setupPayload = $"{user.Id}|{user.SecurityStamp}";
            var setupToken = _setupProtector.Protect(setupPayload, TimeSpan.FromMinutes(10));
            return Ok(new
            {
                status = "mfa_setup_required",
                mfaEnrolled = false,
                setupToken,
                message = "Mandatory authenticator-app TOTP MFA enrollment is required before accessing the admin dashboard. Codes are generated in an authenticator app, not sent by email."
            });
        }

        // Issue pending 2FA cookie so user must complete TOTP or recovery code verification.
        var twoFactorIdentity = new ClaimsIdentity(IdentityConstants.TwoFactorUserIdScheme);
        twoFactorIdentity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        await HttpContext.SignInAsync(
            IdentityConstants.TwoFactorUserIdScheme,
            new ClaimsPrincipal(twoFactorIdentity),
            new AuthenticationProperties { IsPersistent = false, ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5) });

        return Ok(new
        {
            status = "mfa_required",
            mfaEnrolled = true,
            message = "Enter the 6-digit code from your authenticator app (for example Google Authenticator or Microsoft Authenticator) or a recovery code. Codes are not sent by email."
        });
    }

    [HttpPost("mfa/setup")]
    [AllowAnonymous]
    public async Task<IActionResult> GetMfaSetup([FromBody] MfaSetupInitRequest? request)
    {
        SetNoCacheHeaders();

        var user = await ResolveUserFromSetupTokenOrAdminSessionAsync(request?.SetupToken);
        if (user is null)
            return Unauthorized(new { error = "Valid administrator authentication or setup token is required." });

        // Preserve any existing valid authenticator key so we never unnecessarily rotate keys.
        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrWhiteSpace(key))
        {
            await users.ResetAuthenticatorKeyAsync(user);
            key = await users.GetAuthenticatorKeyAsync(user);
        }

        var normalizedSecret = key!.Replace(" ", string.Empty).ToUpperInvariant();
        var formattedKey = FormatKey(normalizedSecret);
        var email = user.Email ?? user.UserName ?? $"admin-{user.Id}";
        var uri = BuildTotpProvisioningUri(email, normalizedSecret);
        var qrCodeDataUrl = GenerateQrCodeSvgDataUrl(uri);

        return Ok(new
        {
            accountEmail = email,
            issuer = "Availync",
            sharedKey = formattedKey,
            authenticatorUri = uri,
            qrCodeDataUrl
        });
    }

    [HttpPost("mfa/confirm")]
    [AllowAnonymous]
    public async Task<IActionResult> ConfirmMfaSetup([FromBody] MfaConfirmRequest? request, CancellationToken ct)
    {
        SetNoCacheHeaders();

        if (request is null || string.IsNullOrWhiteSpace(request.Code))
            return BadRequest(new { error = "Verification code is required." });

        var user = await ResolveUserFromSetupTokenOrAdminSessionAsync(request.SetupToken);
        if (user is null)
            return Unauthorized(new { error = "Valid administrator authentication or setup token is required." });

        var cleanCode = request.Code.Replace(" ", string.Empty).Replace("-", string.Empty);
        var valid = await users.VerifyTwoFactorTokenAsync(
            user,
            users.Options.Tokens.AuthenticatorTokenProvider,
            cleanCode);

        if (!valid)
        {
            await users.AccessFailedAsync(user);
            await auditService.LogAsync(user.Id, "AdminMfaEnrollFailed", "User", user.Id,
                "Invalid TOTP code during admin MFA enrollment.", ct);
            return BadRequest(new { error = "Invalid authenticator code. Please try again." });
        }

        await users.ResetAccessFailedCountAsync(user);
        await users.SetTwoFactorEnabledAsync(user, true);
        var recoveryCodes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10))?.ToArray()
            ?? Array.Empty<string>();

        await SignInAdminWithMfaClaimAsync(user, isPersistent: false);
        await auditService.LogAsync(user.Id, "AdminMfaEnrolled", "User", user.Id,
            "Administrator enrolled TOTP MFA and completed sign-in.", ct);

        return Ok(new
        {
            status = "authenticated",
            recoveryCodes,
            message = "Administrator MFA enabled. Store your recovery codes in a safe place."
        });
    }

    [HttpPost("mfa/recovery-codes/regenerate")]
    [Authorize(Policy = AuthPolicies.Admin)]
    public async Task<IActionResult> RegenerateRecoveryCodes([FromBody] MfaRegenerateRequest? request, CancellationToken ct)
    {
        SetNoCacheHeaders();

        if (request is null || string.IsNullOrWhiteSpace(request.Code))
            return BadRequest(new { error = "Your current 6-digit authenticator code is required." });

        var user = await ResolveAuthenticatedAdminAsync();
        if (user is null)
            return Unauthorized(new { error = "Valid MFA-verified administrator session is required." });

        var cleanCode = request.Code.Replace(" ", string.Empty).Replace("-", string.Empty);
        var valid = await users.VerifyTwoFactorTokenAsync(
            user,
            users.Options.Tokens.AuthenticatorTokenProvider,
            cleanCode);

        if (!valid)
        {
            await auditService.LogAsync(user.Id, "AdminRecoveryRegenFailed", "User", user.Id,
                "Invalid TOTP code while attempting recovery-code regeneration.", ct);
            return Unauthorized(new { error = "Invalid authenticator code." });
        }

        var recoveryCodes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10))?.ToArray()
            ?? Array.Empty<string>();
        await auditService.LogAsync(user.Id, "AdminRecoveryCodesRegenerated", "User", user.Id,
            "Administrator regenerated 10 single-use recovery codes.", ct);

        return Ok(new
        {
            recoveryCodes,
            message = "New recovery codes generated. Previous recovery codes are no longer valid."
        });
    }

    [HttpPost("mfa/reenroll/start")]
    [Authorize(Policy = AuthPolicies.Admin)]
    public async Task<IActionResult> StartMfaReenroll([FromBody] MfaReenrollStartRequest? request, CancellationToken ct)
    {
        SetNoCacheHeaders();

        if (request is null || string.IsNullOrEmpty(request.Password))
            return BadRequest(new { error = "Your current administrator password is required." });

        var user = await ResolveAuthenticatedAdminAsync();
        if (user is null)
            return Unauthorized(new { error = "Valid MFA-verified administrator session is required." });

        var passwordCheck = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!passwordCheck.Succeeded)
            return Unauthorized(new { error = "Invalid administrator password." });

        await users.ResetAuthenticatorKeyAsync(user);
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.UpdateSecurityStampAsync(user);

        var setupPayload = $"{user.Id}|{user.SecurityStamp}";
        var setupToken = _setupProtector.Protect(setupPayload, TimeSpan.FromMinutes(10));
        await auditService.LogAsync(user.Id, "AdminMfaReenrollStarted", "User", user.Id,
            "MFA-verified administrator initiated secure authenticator re-enrollment.", ct);

        return Ok(new
        {
            status = "mfa_setup_required",
            mfaEnrolled = false,
            setupToken,
            message = "Scan the new QR code in your authenticator app and enter the 6-digit code to finish re-enrollment."
        });
    }

    [HttpPost("mfa/verify")]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyMfa([FromBody] MfaVerifyRequest? request, CancellationToken ct)
    {
        if (request is null || (string.IsNullOrWhiteSpace(request.Code) && string.IsNullOrWhiteSpace(request.RecoveryCode)))
            return BadRequest(new { error = "An authenticator code or recovery code is required." });

        var authResult = await HttpContext.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme);
        var idStr = authResult.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(idStr, out int userId))
            return Unauthorized(new { error = "MFA session expired. Please sign in again." });

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || !user.EmailConfirmed || !await users.IsInRoleAsync(user, "Admin"))
            return Unauthorized(new { error = "Administrator account is not eligible." });

        if (await users.IsLockedOutAsync(user))
            return Unauthorized(new { error = "Account is temporarily locked." });

        bool verified;
        if (!string.IsNullOrWhiteSpace(request.RecoveryCode))
        {
            var res = await users.RedeemTwoFactorRecoveryCodeAsync(user, request.RecoveryCode.Trim());
            verified = res.Succeeded;
        }
        else
        {
            var cleanCode = request.Code!.Replace(" ", string.Empty).Replace("-", string.Empty);
            verified = await users.VerifyTwoFactorTokenAsync(
                user,
                users.Options.Tokens.AuthenticatorTokenProvider,
                cleanCode);
        }

        if (!verified)
        {
            await users.AccessFailedAsync(user);
            await auditService.LogAsync(user.Id, "AdminMfaFailed", "User", user.Id,
                "Invalid TOTP or recovery code presented at admin login.", ct);
            return Unauthorized(new { error = "Invalid verification code." });
        }

        await users.ResetAccessFailedCountAsync(user);
        await HttpContext.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme);
        await SignInAdminWithMfaClaimAsync(user, isPersistent: request.RememberMe);
        await auditService.LogAsync(user.Id, "AdminLoginSucceeded", "User", user.Id,
            "Administrator signed in with verified MFA.", ct);

        return Ok(new { status = "authenticated", message = "Administrator signed in with MFA." });
    }

    private async Task SignInAdminWithMfaClaimAsync(ApplicationUser user, bool isPersistent)
    {
        var principal = await signInManager.CreateUserPrincipalAsync(user);
        if (principal.Identity is ClaimsIdentity identity)
        {
            if (!identity.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue))
            {
                identity.AddClaim(new Claim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue));
            }
        }
        await HttpContext.SignInAsync(
            IdentityConstants.ApplicationScheme,
            principal,
            new AuthenticationProperties { IsPersistent = isPersistent });
    }

    private async Task<ApplicationUser?> ResolveUserFromSetupTokenOrAdminSessionAsync(string? setupToken)
    {
        if (!string.IsNullOrWhiteSpace(setupToken))
        {
            try
            {
                var raw = _setupProtector.Unprotect(setupToken);
                var parts = raw.Split('|', 2);
                if (parts.Length == 2 && int.TryParse(parts[0], out int uid))
                {
                    var u = await users.FindByIdAsync(uid.ToString());
                    if (u is { IsActive: true, EmailConfirmed: true } &&
                        !await users.GetTwoFactorEnabledAsync(u) &&
                        string.Equals(u.SecurityStamp, parts[1], StringComparison.Ordinal) &&
                        await users.IsInRoleAsync(u, "Admin"))
                    {
                        return u;
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        if (User.Identity?.IsAuthenticated == true &&
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int authUid))
        {
            var u = await users.FindByIdAsync(authUid.ToString());
            if (u is { IsActive: true, EmailConfirmed: true } &&
                !await users.GetTwoFactorEnabledAsync(u) &&
                await users.IsInRoleAsync(u, "Admin"))
                return u;
        }

        return null;
    }

    private static string FormatKey(string unformattedKey)
    {
        var result = new StringBuilder();
        int currentPosition = 0;
        while (currentPosition + 4 < unformattedKey.Length)
        {
            result.Append(unformattedKey.AsSpan(currentPosition, 4)).Append(' ');
            currentPosition += 4;
        }
        if (currentPosition < unformattedKey.Length)
            result.Append(unformattedKey.AsSpan(currentPosition));
        return result.ToString().ToLowerInvariant();
    }

    private void SetNoCacheHeaders()
    {
        if (Response?.Headers is null) return;
        Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
        Response.Headers["Pragma"] = "no-cache";
    }

    private async Task<ApplicationUser?> ResolveAuthenticatedAdminAsync()
    {
        if (User.Identity?.IsAuthenticated != true ||
            !User.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue) ||
            !int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int authUid))
        {
            return null;
        }

        var user = await users.FindByIdAsync(authUid.ToString());
        if (user is not { IsActive: true, EmailConfirmed: true } ||
            !await users.IsInRoleAsync(user, "Admin"))
        {
            return null;
        }

        return user;
    }

    private static string BuildTotpProvisioningUri(string email, string base32Secret)
    {
        var label = $"Availync:{Uri.EscapeDataString(email)}";
        return $"otpauth://totp/{label}?secret={base32Secret}&issuer=Availync&algorithm=SHA1&digits=6&period=30";
    }

    private static string GenerateQrCodeSvgDataUrl(string provisioningUri)
    {
        using var generator = new QRCodeGenerator();
        using var qrData = generator.CreateQrCode(provisioningUri, QRCodeGenerator.ECCLevel.M);
        var svgQr = new SvgQRCode(qrData);
        var svg = svgQr.GetGraphic(pixelsPerModule: 6, darkColorHex: "#132E26", lightColorHex: "#FFFFFF", drawQuietZones: true);
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
        return $"data:image/svg+xml;base64,{base64}";
    }

    public sealed record AdminLoginRequest(string Email, string Password);
    public sealed record MfaSetupInitRequest(string? SetupToken = null);
    public sealed record MfaConfirmRequest(string Code, string? SetupToken = null);
    public sealed record MfaVerifyRequest(string? Code = null, string? RecoveryCode = null, bool RememberMe = false);
    public sealed record MfaRegenerateRequest(string Code);
    public sealed record MfaReenrollStartRequest(string Password);
}
