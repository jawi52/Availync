using System.Security.Claims;
using System.Text;
using Availync.Api.Email;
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
    IHostEnvironment environment,
    IAdminAuditService? auditService = null,
    OtpService? otpService = null,
    IAvailyncEmailService? emailService = null,
    ILogger<AuthController>? logger = null,
    IOtpStore? otpStore = null,
    IBackgroundEmailQueue? backgroundEmailQueue = null,
    ISqlConnectionFactory? sqlConnectionFactory = null) : ControllerBase
{
    [HttpGet("google/start")]
    [AllowAnonymous]
    public IActionResult StartGoogleLogin(
        [FromQuery] string returnOrigin,
        [FromQuery] bool acceptTerms = false,
        [FromQuery] string? termsVersion = null)
    {
        if (!GoogleIsConfigured())
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "google_auth_not_configured" });

        var allowedOrigins = GetAllowedOrigins();
        if (!TryNormalizeAllowedOrigin(returnOrigin, allowedOrigins, out var normalizedOrigin))
            return BadRequest(new { error = "invalid_return_origin", message = "This application address is not allowed to receive the sign-in response." });

        var properties = signInManager.ConfigureExternalAuthenticationProperties(GoogleDefaults.AuthenticationScheme, Url.ActionLink(nameof(GoogleCallback)));
        properties.Items["availync:terms-accepted"] = acceptTerms ? "true" : "false";
        properties.Items["availync:terms-version"] = NormalizeTermsVersion(termsVersion);
        properties.Items["availync:return-origin"] = normalizedOrigin;
        return Challenge(properties, GoogleDefaults.AuthenticationScheme);
    }

    [HttpPost("google")]
    [AllowAnonymous]
    public IActionResult GoogleLogin([FromBody] GoogleAuthRequest? request)
    {
        if (request is null || !request.AcceptTerms)
            return BadRequest(new { error = "terms_required", message = "Please accept the Terms of Service before continuing." });
        if (!GoogleIsConfigured())
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "google_auth_not_configured" });

        var returnOrigin = request.ReturnOrigin;
        var allowedOrigins = GetAllowedOrigins();
        if (!TryNormalizeAllowedOrigin(returnOrigin, allowedOrigins, out var normalizedOrigin))
            return BadRequest(new { error = "invalid_return_origin", message = "This application address is not allowed to receive the sign-in response." });

        var properties = signInManager.ConfigureExternalAuthenticationProperties(GoogleDefaults.AuthenticationScheme, Url.ActionLink(nameof(GoogleCallback)));
        properties.Items["availync:terms-accepted"] = "true";
        properties.Items["availync:terms-version"] = NormalizeTermsVersion(request.TermsVersion);
        properties.Items["availync:return-origin"] = normalizedOrigin;
        return Challenge(properties, GoogleDefaults.AuthenticationScheme);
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
        var allowedReturnOrigins = GetAllowedOrigins();
        if (configuredFrontend is not null && TryNormalizeAllowedOrigin(configuredFrontend, allowedReturnOrigins, out var normalizedFrontend))
            configuredFrontend = normalizedFrontend;
        else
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
        bool oauthTermsAccepted = externalTicket.Properties?.Items.TryGetValue("availync:terms-accepted", out var consentValue) == true
            && string.Equals(consentValue, "true", StringComparison.Ordinal);
        string termsVersion = externalTicket.Properties?.Items.TryGetValue("availync:terms-version", out var tv) == true && !string.IsNullOrWhiteSpace(tv)
            ? tv
            : AuthConstants.CurrentTermsVersion;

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

            if (await users.IsLockedOutAsync(linkedUser))
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Redirect($"{frontend}/auth/callback?status=account_locked");
            }

            if (await users.IsInRoleAsync(linkedUser, "Admin"))
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Redirect($"{frontend}/auth/callback?status=admin_portal_required");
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
                if (auditService is not null)
                    await auditService.RecordTermsAcceptanceAsync(linkedUser.Id, termsVersion, "GoogleOAuth", HttpContext.RequestAborted);
            }

            await signInManager.SignInAsync(linkedUser, isPersistent: true);
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            if (!string.IsNullOrWhiteSpace(linkedUser.Email))
            {
                await QueueOrSendEmailSafeAsync(
                    linkedUser.Email,
                    AvailyncEmailTemplates.BuildSecurityAlertEmail(
                        linkedUser.DisplayName,
                        "New Google sign-in",
                        $"Your Availync account was signed in using Google OAuth on {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm 'UTC'}.",
                        $"{frontend}/account/security"),
                    HttpContext.RequestAborted);
            }
            return Redirect($"{frontend}/auth/callback?status=success");
        }

        string? email = info.Principal.FindFirstValue(ClaimTypes.Email);
        string? verifiedClaim = info.Principal.FindFirstValue("google_email_verified")
            ?? info.Principal.FindFirstValue("google_verified_email_v2");
        bool emailVerified = string.Equals(verifiedClaim, "true", StringComparison.OrdinalIgnoreCase);
        string? hostedDomain = info.Principal.FindFirstValue("google_hosted_domain");
        string emailDomain = email?.Split('@').LastOrDefault() ?? string.Empty;
        bool googleIsAuthoritativeForEmail =
            emailDomain.Equals("gmail.com", StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(hostedDomain) &&
             emailDomain.Equals(hostedDomain, StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrWhiteSpace(email) || email.Length > 256 ||
            !emailVerified || !googleIsAuthoritativeForEmail)
        {
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return Redirect($"{frontend}/auth/callback?status=google_email_not_verified");
        }

        // Securely link verified authoritative Google identity to an existing CONFIRMED, active, non-locked, non-Admin account.
        // Unverified accounts remain blocked from silent auto-linking to prevent pre-hijacking.
        var existingEmailUser = await users.FindByEmailAsync(email);
        if (existingEmailUser is not null)
        {
            if (!existingEmailUser.IsActive)
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Redirect($"{frontend}/auth/callback?status=account_unavailable");
            }

            if (await users.IsLockedOutAsync(existingEmailUser))
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Redirect($"{frontend}/auth/callback?status=account_locked");
            }

            if (await users.IsInRoleAsync(existingEmailUser, "Admin"))
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Redirect($"{frontend}/auth/callback?status=admin_portal_required");
            }

            bool wasUnconfirmed = !existingEmailUser.EmailConfirmed;
            if (wasUnconfirmed)
            {
                if (existingEmailUser.TermsAcceptedAtUtc is null && !oauthTermsAccepted)
                {
                    await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return Redirect($"{frontend}/auth/callback?status=terms_required");
                }

                // Clear any unverified password before confirming via authoritative Google OAuth to prevent pre-hijacking.
                if (await users.HasPasswordAsync(existingEmailUser))
                {
                    var removePwd = await users.RemovePasswordAsync(existingEmailUser);
                    if (!removePwd.Succeeded)
                    {
                        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                        return Redirect($"{frontend}/auth/callback?status=account_update_failed");
                    }
                    await users.UpdateSecurityStampAsync(existingEmailUser);
                }

                existingEmailUser.EmailConfirmed = true;
                if (existingEmailUser.TermsAcceptedAtUtc is null)
                {
                    existingEmailUser.TermsAcceptedAtUtc = DateTime.UtcNow;
                }
                var confirmUpdate = await users.UpdateAsync(existingEmailUser);
                if (!confirmUpdate.Succeeded)
                {
                    await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return Redirect($"{frontend}/auth/callback?status=account_update_failed");
                }
                if (auditService is not null)
                    await auditService.RecordTermsAcceptanceAsync(existingEmailUser.Id, termsVersion, "GoogleOAuth", HttpContext.RequestAborted);
                await ConsumePendingVerificationOtpsAsync(existingEmailUser.Id, HttpContext.RequestAborted);
            }

            if (existingEmailUser.TermsAcceptedAtUtc is null)
            {
                if (!oauthTermsAccepted)
                {
                    await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return Redirect($"{frontend}/auth/callback?status=terms_required");
                }
                existingEmailUser.TermsAcceptedAtUtc = DateTime.UtcNow;
                var termsUpdate = await users.UpdateAsync(existingEmailUser);
                if (!termsUpdate.Succeeded)
                {
                    await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return Redirect($"{frontend}/auth/callback?status=account_update_failed");
                }
                if (auditService is not null)
                    await auditService.RecordTermsAcceptanceAsync(existingEmailUser.Id, termsVersion, "GoogleOAuth", HttpContext.RequestAborted);
            }

            var existingLogins = await users.GetLoginsAsync(existingEmailUser);
            bool alreadyHasSameLogin = existingLogins.Any(l =>
                string.Equals(l.LoginProvider, info.LoginProvider, StringComparison.Ordinal) &&
                string.Equals(l.ProviderKey, info.ProviderKey, StringComparison.Ordinal));
            if (!alreadyHasSameLogin)
            {
                var linkResult = await users.AddLoginAsync(
                    existingEmailUser,
                    new UserLoginInfo(info.LoginProvider, info.ProviderKey, info.ProviderDisplayName));
                if (!linkResult.Succeeded)
                {
                    await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return Redirect($"{frontend}/auth/callback?status=account_link_failed");
                }
            }

            await signInManager.SignInAsync(existingEmailUser, isPersistent: true);
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            if (!string.IsNullOrWhiteSpace(existingEmailUser.Email))
            {
                var emailContent = wasUnconfirmed
                    ? AvailyncEmailTemplates.BuildWelcomeEmail(existingEmailUser.DisplayName, frontend)
                    : AvailyncEmailTemplates.BuildSecurityAlertEmail(
                        existingEmailUser.DisplayName,
                        "Google sign-in linked",
                        $"Your verified Google account was used to sign in to Availync on {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm 'UTC'}.",
                        $"{frontend}/account/security");
                await QueueOrSendEmailSafeAsync(
                    existingEmailUser.Email,
                    emailContent,
                    HttpContext.RequestAborted);
            }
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

        var assigned = await users.AddToRoleAsync(user, "Customer");
        if (!assigned.Succeeded)
        {
            await users.RemoveLoginAsync(user, info.LoginProvider, info.ProviderKey);
            await users.DeleteAsync(user);
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return Redirect($"{frontend}/auth/callback?status=role_assignment_failed");
        }

        if (auditService is not null)
            await auditService.RecordTermsAcceptanceAsync(user.Id, termsVersion, "GoogleOAuth", HttpContext.RequestAborted);

        await signInManager.SignInAsync(user, isPersistent: true);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        await QueueOrSendEmailSafeAsync(
            email,
            AvailyncEmailTemplates.BuildWelcomeEmail(user.DisplayName, frontend),
            HttpContext.RequestAborted);
        return Redirect($"{frontend}/auth/callback?status=success");
    }

    [HttpGet("csrf")]
    [AllowAnonymous]
    [DisableRateLimiting]
    public IActionResult GetCsrfToken([FromServices] Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { requestToken = tokens.RequestToken, headerName = tokens.HeaderName });
    }

    [HttpGet("session")]
    [AllowAnonymous]
    [DisableRateLimiting]
    public async Task<IActionResult> Session()
    {
        var payload = await BuildCurrentUserPayloadAsync();
        return Ok(new { authenticated = payload is not null, user = payload });
    }

    [HttpGet("me")]
    [Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
    [DisableRateLimiting]
    public async Task<IActionResult> Me()
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(id, out int userId)) return Unauthorized();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || !user.EmailConfirmed) return Unauthorized();

        var roles = await users.GetRolesAsync(user);
        bool isAdmin = roles.Any(r => r.Equals("Admin", StringComparison.OrdinalIgnoreCase));
        bool mfaVerified = User.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue);
        if (isAdmin && !mfaVerified)
        {
            return Unauthorized(new { error = "admin_mfa_required", message = "Administrator sessions require MFA verification." });
        }

        return Ok(await BuildUserPayloadAsync(user, roles));
    }

    private async Task<object?> BuildCurrentUserPayloadAsync()
    {
        if (User.Identity?.IsAuthenticated != true)
            return null;
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(id, out int userId))
            return null;
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || !user.EmailConfirmed)
            return null;
        var roles = await users.GetRolesAsync(user);
        bool isAdmin = roles.Any(r => r.Equals("Admin", StringComparison.OrdinalIgnoreCase));
        bool mfaVerified = User.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue);
        if (isAdmin && !mfaVerified)
            return null;
        return await BuildUserPayloadAsync(user, roles);
    }

    private async Task<object> BuildUserPayloadAsync(ApplicationUser user, IList<string> roles)
    {
        bool hasProviderProfile = await profiles.HasProviderProfileAsync(user.Id);
        bool hasPassword = await users.HasPasswordAsync(user);
        bool twoFactorEnabled = await users.GetTwoFactorEnabledAsync(user);
        string? acceptedVersion = auditService is not null
            ? await auditService.GetLatestTermsVersionAsync(user.Id, HttpContext.RequestAborted)
            : null;
        bool requiresTermsAcceptance = user.TermsAcceptedAtUtc is null ||
            (acceptedVersion is not null && !string.Equals(acceptedVersion, AuthConstants.CurrentTermsVersion, StringComparison.Ordinal));

        return new
        {
            id = user.Id,
            displayName = user.DisplayName,
            email = user.Email,
            roles,
            hasProviderProfile,
            hasPassword,
            twoFactorEnabled,
            termsAcceptedAtUtc = user.TermsAcceptedAtUtc,
            acceptedTermsVersion = acceptedVersion,
            currentTermsVersion = AuthConstants.CurrentTermsVersion,
            requiresTermsAcceptance
        };
    }

    [HttpPost("logout")]
    [Authorize]
    [DisableRateLimiting]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return Ok(new { message = "Logged out successfully." });
    }

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] RegisterRequest? request)
    {
        if (request is null || !request.AcceptTerms)
            return BadRequest(new { error = "Please accept the Terms of Service before registering." });
        if (string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Trim().Length > 100)
            return BadRequest(new { error = "Display name is required (max 100 characters)." });
        if (string.IsNullOrWhiteSpace(request.Email) || request.Email.Trim().Length > 256)
            return BadRequest(new { error = "A valid email address is required." });
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 10)
            return BadRequest(new { error = "Password must be at least 10 characters long." });
        if (request.Password != request.ConfirmPassword)
            return BadRequest(new { error = "Passwords do not match." });

        var email = request.Email.Trim();
        bool requireEmailOtp = configuration.GetValue<bool>("Authentication:RequireVerifiedEmailOtpOnRegister")
            && otpService is not null
            && emailService is not null;

        var existingUser = await users.FindByEmailAsync(email);
        if (existingUser is not null)
        {
            if (existingUser.IsActive && !existingUser.EmailConfirmed)
            {
                string pendingMessage = "An unverified account with this email already exists. Enter your 6-digit verification code or request a new code.";
                if (requireEmailOtp)
                {
                    try
                    {
                        var retryOtp = await IssueOtpAsync(existingUser.Id, email, OtpPurpose.EmailVerification, HttpContext.RequestAborted);
                        if (retryOtp.Issued && !string.IsNullOrWhiteSpace(retryOtp.Code))
                        {
                            await SendEmailSafeAsync(
                                email,
                                AvailyncEmailTemplates.BuildEmailVerificationOtpEmail(
                                    existingUser.DisplayName,
                                    retryOtp.Code,
                                    retryOtp.ExpiryMinutes),
                                HttpContext.RequestAborted);
                            pendingMessage = "An unverified account already exists for this email. We sent a fresh 6-digit verification code to your inbox.";
                        }
                        else if (retryOtp.CooldownRemainingSeconds > 0)
                        {
                            pendingMessage = $"An unverified account already exists for this email. Enter your existing 6-digit code or wait {retryOtp.CooldownRemainingSeconds}s to request a new one.";
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger?.LogWarning(ex, "Could not re-issue verification OTP on registration retry for UserId={UserId}.", existingUser.Id);
                    }
                }

                return Conflict(new
                {
                    error = "email_verification_required",
                    message = pendingMessage,
                    email = existingUser.Email
                });
            }
            return Conflict(new { error = "An account with this email already exists." });
        }

        if (!environment.IsDevelopment() && requireEmailOtp && !emailService!.IsDeliveryEnabled)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Email verification is unavailable. Registration is temporarily disabled." });
        }

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = !requireEmailOtp,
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

        var roleResult = await users.AddToRoleAsync(user, "Customer");
        if (!roleResult.Succeeded)
        {
            await users.DeleteAsync(user);
            return Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Account could not be initialized with Customer role. Ensure reference roles are provisioned.");
        }
        if (auditService is not null)
            await auditService.RecordTermsAcceptanceAsync(user.Id, NormalizeTermsVersion(request.TermsVersion), "EmailRegister", HttpContext.RequestAborted);

        if (requireEmailOtp)
        {
            OtpIssueOutcome otpOutcome;
            try
            {
                otpOutcome = await IssueOtpAsync(user.Id, email, OtpPurpose.EmailVerification, HttpContext.RequestAborted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !HttpContext.RequestAborted.IsCancellationRequested)
            {
                logger?.LogError(ex, "Registration OTP issuance failed for UserId={UserId}. Cleaning up unverified user.", user.Id);
                await CleanupPendingUserDataAsync(user.Id, CancellationToken.None);
                try { await users.DeleteAsync(user); }
                catch (Exception deleteEx) { logger?.LogWarning(deleteEx, "Cleanup delete failed for unverified UserId={UserId}.", user.Id); }
                return StatusCode(StatusCodes.Status503ServiceUnavailable,
                    new { error = "Could not initialize email verification. Please try again in a moment." });
            }

            if (otpOutcome.Issued && !string.IsNullOrWhiteSpace(otpOutcome.Code))
            {
                try
                {
                    using var deliveryTimeout = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
                    deliveryTimeout.CancelAfter(TimeSpan.FromSeconds(12));
                    await emailService!.SendTemplatedAsync(
                        email,
                        AvailyncEmailTemplates.BuildEmailVerificationOtpEmail(
                            user.DisplayName,
                            otpOutcome.Code,
                            otpOutcome.ExpiryMinutes),
                        deliveryTimeout.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !HttpContext.RequestAborted.IsCancellationRequested)
                {
                    logger?.LogWarning(ex, "Registration verification email could not be delivered for UserId={UserId}. Cleaning up unverified user.", user.Id);
                    await CleanupPendingUserDataAsync(user.Id, CancellationToken.None);
                    try { await users.DeleteAsync(user); }
                    catch (Exception deleteEx) { logger?.LogWarning(deleteEx, "Cleanup delete failed for unverified UserId={UserId}.", user.Id); }
                    return StatusCode(StatusCodes.Status503ServiceUnavailable,
                        new { error = "Could not send verification email right now. Please try again shortly." });
                }
            }

            return StatusCode(StatusCodes.Status201Created, new
            {
                id = user.Id,
                displayName = user.DisplayName,
                email = user.Email,
                verificationRequired = true,
                expiresInMinutes = otpOutcome.ExpiryMinutes,
                termsVersion = NormalizeTermsVersion(request.TermsVersion),
                message = "Account created. Enter the 6-digit verification code sent to your email address."
            });
        }

        await signInManager.SignInAsync(user, isPersistent: false);
        await QueueOrSendEmailSafeAsync(
            email,
            AvailyncEmailTemplates.BuildWelcomeEmail(user.DisplayName, ResolveFrontendBaseUrl()),
            HttpContext.RequestAborted);

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = user.Id,
            displayName = user.DisplayName,
            email = user.Email,
            verificationRequired = false,
            termsVersion = NormalizeTermsVersion(request.TermsVersion),
            message = "Account created and signed in."
        });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest? request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
            return BadRequest(new { error = "Email and password are required." });

        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive)
            return Unauthorized(new { error = "Invalid email or password." });

        if (await users.IsLockedOutAsync(user))
            return Unauthorized(new { error = "Account temporarily locked. Try again later." });

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.AccessFailedAsync(user);
            return Unauthorized(new { error = "Invalid email or password." });
        }

        await users.ResetAccessFailedCountAsync(user);

        if (!user.EmailConfirmed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = "email_verification_required",
                message = "Please verify your email address with the 6-digit code sent to your inbox before signing in."
            });
        }

        if (await users.IsInRoleAsync(user, "Admin"))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = "admin_portal_required",
                message = "Administrator accounts must sign in through the dedicated Admin Portal with MFA."
            });
        }

        await signInManager.SignInAsync(user, isPersistent: request.RememberMe);

        if (configuration.GetValue("Email:SendLoginAlerts", true) && !string.IsNullOrWhiteSpace(user.Email))
        {
            await QueueOrSendEmailSafeAsync(
                user.Email,
                AvailyncEmailTemplates.BuildSecurityAlertEmail(
                    user.DisplayName,
                    "New sign-in to Availync",
                    $"Your account signed in with email and password on {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm 'UTC'}.",
                    $"{ResolveFrontendBaseUrl()}/account/security"),
                HttpContext.RequestAborted);
        }

        return Ok(new { message = "Signed in successfully." });
    }

    [HttpPost("set-password")]
    [Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
    public async Task<IActionResult> SetPassword([FromBody] SetPasswordRequest? request)
    {
        if (request is null || string.IsNullOrEmpty(request.NewPassword) || request.NewPassword.Length < 10)
            return BadRequest(new { error = "Password must be at least 10 characters long." });
        if (request.NewPassword != request.ConfirmPassword)
            return BadRequest(new { error = "Passwords do not match." });

        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(id, out int userId)) return Unauthorized();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || !user.EmailConfirmed) return Unauthorized();

        if (await users.HasPasswordAsync(user))
            return BadRequest(new { error = "Your account already has a password. Use password reset or change password." });

        var addResult = await users.AddPasswordAsync(user, request.NewPassword);
        if (!addResult.Succeeded)
            return BadRequest(new { error = string.Join(" ", addResult.Errors.Select(e => e.Description)) });

        await users.UpdateSecurityStampAsync(user);
        await RefreshSignInPreservingVerifiedMfaAsync(user);
        if (!string.IsNullOrWhiteSpace(user.Email))
        {
            await QueueOrSendEmailSafeAsync(
                user.Email,
                AvailyncEmailTemplates.BuildPasswordChangedEmail(
                    user.DisplayName,
                    DateTimeOffset.UtcNow,
                    $"{ResolveFrontendBaseUrl()}/account/security"),
                HttpContext.RequestAborted);
        }
        return Ok(new { message = "Availync password created. You can now sign in with email and password or Google." });
    }

    [HttpPost("accept-terms")]
    [Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
    public async Task<IActionResult> AcceptTerms([FromBody] AcceptTermsRequest? request)
    {
        if (request is null || !request.AcceptTerms)
            return BadRequest(new { error = "Explicit acceptance is required." });

        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(id, out int userId)) return Unauthorized();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || !user.EmailConfirmed) return Unauthorized();

        var version = NormalizeTermsVersion(request.TermsVersion);
        user.TermsAcceptedAtUtc = DateTime.UtcNow;
        var update = await users.UpdateAsync(user);
        if (!update.Succeeded)
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = "Could not record terms acceptance." });

        if (auditService is not null)
            await auditService.RecordTermsAcceptanceAsync(user.Id, version, "ExplicitAcceptance", HttpContext.RequestAborted);

        return Ok(new { message = "Terms acceptance recorded.", termsVersion = version, termsAcceptedAtUtc = user.TermsAcceptedAtUtc });
    }

    [HttpPost("confirm-email")]
    [AllowAnonymous]
    public async Task<IActionResult> ConfirmEmail([FromBody] ConfirmEmailRequest? request)
    {
        if (request is null || request.UserId <= 0 || string.IsNullOrWhiteSpace(request.Token))
            return BadRequest(new { error = "Invalid confirmation request." });

        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (user is null)
            return BadRequest(new { error = "Invalid confirmation request." });

        string decodedToken;
        try
        {
            decodedToken = PasswordResetService.DecodeToken(request.Token);
        }
        catch (FormatException)
        {
            decodedToken = request.Token;
        }

        var result = await users.ConfirmEmailAsync(user, decodedToken);
        return result.Succeeded
            ? Ok(new { message = "Email confirmed successfully." })
            : BadRequest(new { error = "Invalid or expired email confirmation token." });
    }

    [HttpPost("otp/verify-email")]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyEmailOtp([FromBody] VerifyEmailOtpRequest? request)
    {
        if (otpService is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "OTP service is unavailable." });
        if (request is null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code))
            return BadRequest(new { error = "Email and 6-digit verification code are required." });

        var email = request.Email.Trim();
        var user = await users.FindByEmailAsync(email);
        if (user is null || !user.IsActive)
            return BadRequest(new { error = "Invalid or expired verification code." });

        if (user.EmailConfirmed)
            return Ok(new { message = "Email address is already verified. Please sign in.", alreadyVerified = true });

        var outcome = await VerifyOtpAsync(user.Id, email, OtpPurpose.EmailVerification, request.Code, HttpContext.RequestAborted);
        if (!outcome.Succeeded)
        {
            if (string.Equals(outcome.ErrorCode, "otp_attempts_exceeded", StringComparison.Ordinal))
                return StatusCode(StatusCodes.Status429TooManyRequests, new { error = outcome.Message });
            return BadRequest(new { error = outcome.Message ?? "Invalid or expired verification code." });
        }

        user.EmailConfirmed = true;
        var update = await users.UpdateAsync(user);
        if (!update.Succeeded)
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = "Could not complete email verification." });

        if (await users.IsInRoleAsync(user, "Admin"))
        {
            return Ok(new
            {
                message = "Email verified. Administrator accounts must sign in through the dedicated Admin Portal with MFA.",
                adminPortalRequired = true
            });
        }

        await signInManager.SignInAsync(user, isPersistent: false);
        await QueueOrSendEmailSafeAsync(
            email,
            AvailyncEmailTemplates.BuildWelcomeEmail(user.DisplayName, ResolveFrontendBaseUrl()),
            HttpContext.RequestAborted);

        return Ok(new { message = "Email verified successfully. Welcome to Availync!" });
    }

    [HttpPost("otp/resend-verification")]
    [AllowAnonymous]
    public async Task<IActionResult> ResendVerificationOtp([FromBody] EmailOtpRequest? request)
    {
        if (otpService is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "OTP service is unavailable." });
        if (request is null || string.IsNullOrWhiteSpace(request.Email))
            return BadRequest(new { error = "A valid email address is required." });

        var email = request.Email.Trim();
        var user = await users.FindByEmailAsync(email);
        if (user is not null && user.IsActive && !user.EmailConfirmed)
        {
            var outcome = await IssueOtpAsync(user.Id, email, OtpPurpose.EmailVerification, HttpContext.RequestAborted);
            if (!outcome.Issued && outcome.CooldownRemainingSeconds > 0)
            {
                return StatusCode(StatusCodes.Status429TooManyRequests, new
                {
                    error = $"Please wait {outcome.CooldownRemainingSeconds} seconds before requesting another verification code.",
                    cooldownRemainingSeconds = outcome.CooldownRemainingSeconds
                });
            }

            if (outcome.Issued && !string.IsNullOrWhiteSpace(outcome.Code))
            {
                await SendEmailSafeAsync(
                    email,
                    AvailyncEmailTemplates.BuildEmailVerificationOtpEmail(
                        user.DisplayName,
                        outcome.Code,
                        outcome.ExpiryMinutes),
                    HttpContext.RequestAborted);
            }
        }

        return Accepted(new
        {
            message = "If an unverified account exists for this email, a new verification code has been sent.",
            expiresInMinutes = otpService?.ExpiryMinutes ?? 5
        });
    }

    [HttpPost("otp/login/request")]
    [AllowAnonymous]
    public async Task<IActionResult> RequestPasswordlessLoginOtp([FromBody] EmailOtpRequest? request)
    {
        if (otpService is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "OTP sign-in is currently unavailable." });
        if (request is null || string.IsNullOrWhiteSpace(request.Email))
            return BadRequest(new { error = "A valid email address is required." });

        var email = request.Email.Trim();
        var user = await users.FindByEmailAsync(email);
        if (user is not null && user.IsActive && user.EmailConfirmed &&
            !await users.IsLockedOutAsync(user) &&
            !await users.IsInRoleAsync(user, "Admin"))
        {
            var outcome = await IssueOtpAsync(user.Id, email, OtpPurpose.PasswordlessLogin, HttpContext.RequestAborted);
            if (outcome.Issued && !string.IsNullOrWhiteSpace(outcome.Code))
            {
                await SendEmailSafeAsync(
                    email,
                    AvailyncEmailTemplates.BuildPasswordlessLoginOtpEmail(
                        user.DisplayName,
                        outcome.Code,
                        outcome.ExpiryMinutes,
                        HttpContext.Connection.RemoteIpAddress?.ToString()),
                    HttpContext.RequestAborted);
            }
        }

        return Accepted(new
        {
            message = "If an eligible account exists for this email, a one-time sign-in code has been sent.",
            expiresInMinutes = otpService?.ExpiryMinutes ?? 5
        });
    }

    [HttpPost("otp/login/verify")]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyPasswordlessLoginOtp([FromBody] VerifyLoginOtpRequest? request)
    {
        if (otpService is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "OTP sign-in is currently unavailable." });
        if (request is null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code))
            return BadRequest(new { error = "Email and 6-digit sign-in code are required." });

        var email = request.Email.Trim();
        var user = await users.FindByEmailAsync(email);
        if (user is null || !user.IsActive)
            return Unauthorized(new { error = "Invalid or expired sign-in code." });

        if (await users.IsLockedOutAsync(user))
            return Unauthorized(new { error = "Account temporarily locked. Try again later." });

        var outcome = await VerifyOtpAsync(user.Id, email, OtpPurpose.PasswordlessLogin, request.Code, HttpContext.RequestAborted);
        if (!outcome.Succeeded)
        {
            await users.AccessFailedAsync(user);
            return Unauthorized(new { error = outcome.Message ?? "Invalid or expired sign-in code." });
        }

        await users.ResetAccessFailedCountAsync(user);

        if (!user.EmailConfirmed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = "email_verification_required",
                message = "Please verify your email address before signing in."
            });
        }

        if (await users.IsInRoleAsync(user, "Admin"))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = "admin_portal_required",
                message = "Administrator accounts must sign in through the dedicated Admin Portal with MFA."
            });
        }

        await signInManager.SignInAsync(user, isPersistent: request.RememberMe);

        if (configuration.GetValue("Email:SendLoginAlerts", true) && !string.IsNullOrWhiteSpace(user.Email))
        {
            await QueueOrSendEmailSafeAsync(
                user.Email,
                AvailyncEmailTemplates.BuildSecurityAlertEmail(
                    user.DisplayName,
                    "New sign-in with email OTP",
                    $"Your Availync account signed in with a one-time email verification code on {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm 'UTC'}.",
                    $"{ResolveFrontendBaseUrl()}/account/security"),
                HttpContext.RequestAborted);
        }

        return Ok(new { message = "Signed in successfully." });
    }

    [HttpPost("email/change-reauth")]
    [Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
    public async Task<IActionResult> RequestEmailChangeReauth()
    {
        if (otpService is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "OTP service is unavailable." });

        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(id, out int userId)) return Unauthorized();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || !user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email))
            return Unauthorized();

        var outcome = await IssueOtpAsync(user.Id, user.Email, OtpPurpose.EmailChangeReauth, HttpContext.RequestAborted);
        if (!outcome.Issued && outcome.CooldownRemainingSeconds > 0)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                error = $"Please wait {outcome.CooldownRemainingSeconds} seconds before requesting another security code.",
                cooldownRemainingSeconds = outcome.CooldownRemainingSeconds
            });
        }

        if (outcome.Issued && !string.IsNullOrWhiteSpace(outcome.Code))
        {
            await SendEmailSafeAsync(
                user.Email,
                AvailyncEmailTemplates.BuildEmailChangeReauthOtpEmail(
                    user.DisplayName,
                    outcome.Code,
                    outcome.ExpiryMinutes),
                HttpContext.RequestAborted);
        }

        return Ok(new
        {
            message = "Security verification code sent to your current email address.",
            expiresInMinutes = outcome.ExpiryMinutes
        });
    }

    [HttpPost("email/change-request")]
    [Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
    public async Task<IActionResult> RequestEmailChange([FromBody] RequestEmailChangeRequest? request)
    {
        if (otpService is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "OTP service is unavailable." });
        if (request is null || string.IsNullOrWhiteSpace(request.NewEmail) || request.NewEmail.Trim().Length > 256)
            return BadRequest(new { error = "A valid new email address is required." });

        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(id, out int userId)) return Unauthorized();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || !user.EmailConfirmed) return Unauthorized();

        if (await users.HasPasswordAsync(user))
        {
            if (string.IsNullOrEmpty(request.CurrentPassword) ||
                !await users.CheckPasswordAsync(user, request.CurrentPassword))
            {
                return Unauthorized(new { error = "Current password is incorrect." });
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(user.Email) || string.IsNullOrWhiteSpace(request.CurrentEmailCode))
            {
                return Unauthorized(new
                {
                    error = "reauth_required",
                    message = "Please verify your current email address with a one-time security code before changing your email."
                });
            }

            var reauthOutcome = await VerifyOtpAsync(
                user.Id,
                user.Email,
                OtpPurpose.EmailChangeReauth,
                request.CurrentEmailCode,
                HttpContext.RequestAborted);
            if (!reauthOutcome.Succeeded)
            {
                if (string.Equals(reauthOutcome.ErrorCode, "otp_attempts_exceeded", StringComparison.Ordinal))
                    return StatusCode(StatusCodes.Status429TooManyRequests, new { error = reauthOutcome.Message });
                return Unauthorized(new
                {
                    error = "reauth_failed",
                    message = reauthOutcome.Message ?? "Invalid or expired security verification code."
                });
            }
        }

        var newEmail = request.NewEmail.Trim();
        if (!IsValidEmailFormat(newEmail))
            return BadRequest(new { error = "Please enter a valid email address." });

        if (string.Equals(user.Email, newEmail, StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { error = "The new email address must differ from your current email." });

        var existing = await users.FindByEmailAsync(newEmail);
        if (existing is not null && existing.Id != user.Id)
            return Conflict(new { error = "That email address is already associated with another account." });

        var outcome = await IssueOtpAsync(user.Id, newEmail, OtpPurpose.EmailChange, HttpContext.RequestAborted);
        if (!outcome.Issued && outcome.CooldownRemainingSeconds > 0)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                error = $"Please wait {outcome.CooldownRemainingSeconds} seconds before requesting another email change code.",
                cooldownRemainingSeconds = outcome.CooldownRemainingSeconds
            });
        }

        if (outcome.Issued && !string.IsNullOrWhiteSpace(outcome.Code))
        {
            await SendEmailSafeAsync(
                newEmail,
                AvailyncEmailTemplates.BuildEmailChangeOtpEmail(
                    user.DisplayName,
                    newEmail,
                    outcome.Code,
                    outcome.ExpiryMinutes),
                HttpContext.RequestAborted);
        }

        return Ok(new
        {
            message = "Verification code sent to your new email address.",
            expiresInMinutes = outcome.ExpiryMinutes
        });
    }

    [HttpPost("email/change-confirm")]
    [Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
    public async Task<IActionResult> ConfirmEmailChange([FromBody] ConfirmEmailChangeRequest? request)
    {
        if (otpService is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "OTP service is unavailable." });
        if (request is null || string.IsNullOrWhiteSpace(request.NewEmail) || string.IsNullOrWhiteSpace(request.Code))
            return BadRequest(new { error = "New email and 6-digit verification code are required." });

        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(id, out int userId)) return Unauthorized();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || !user.EmailConfirmed) return Unauthorized();

        var newEmail = request.NewEmail.Trim();
        var existing = await users.FindByEmailAsync(newEmail);
        if (existing is not null && existing.Id != user.Id)
            return Conflict(new { error = "That email address is already associated with another account." });

        var outcome = await VerifyOtpAsync(user.Id, newEmail, OtpPurpose.EmailChange, request.Code, HttpContext.RequestAborted);
        if (!outcome.Succeeded)
        {
            if (string.Equals(outcome.ErrorCode, "otp_attempts_exceeded", StringComparison.Ordinal))
                return StatusCode(StatusCodes.Status429TooManyRequests, new { error = outcome.Message });
            return BadRequest(new { error = outcome.Message ?? "Invalid or expired verification code." });
        }

        string oldEmail = user.Email ?? string.Empty;
        user.Email = newEmail;
        user.UserName = newEmail;
        user.EmailConfirmed = true;
        var update = await users.UpdateAsync(user);
        if (!update.Succeeded)
            return BadRequest(new { error = string.Join(" ", update.Errors.Select(e => e.Description)) });

        await users.UpdateSecurityStampAsync(user);
        await RefreshSignInPreservingVerifiedMfaAsync(user);

        if (!string.IsNullOrWhiteSpace(oldEmail))
        {
            await SendEmailSafeAsync(
                oldEmail,
                AvailyncEmailTemplates.BuildEmailChangedSecurityAlertEmail(
                    user.DisplayName,
                    oldEmail,
                    newEmail,
                    DateTimeOffset.UtcNow),
                HttpContext.RequestAborted);
        }

        return Ok(new { message = "Email address updated successfully.", email = newEmail });
    }

    private async Task RefreshSignInPreservingVerifiedMfaAsync(ApplicationUser user)
    {
        bool hadVerifiedMfa = User.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue);
        if (!hadVerifiedMfa)
        {
            await signInManager.RefreshSignInAsync(user);
            return;
        }

        var principal = await signInManager.CreateUserPrincipalAsync(user);
        if (principal.Identity is ClaimsIdentity identity &&
            !identity.HasClaim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue))
        {
            identity.AddClaim(new Claim(AuthConstants.AdminMfaAmrClaimType, AuthConstants.AdminMfaAmrClaimValue));
        }

        await HttpContext.SignInAsync(IdentityConstants.ApplicationScheme, principal);
    }

    private async Task ConsumePendingVerificationOtpsAsync(int userId, CancellationToken ct)
    {
        if (sqlConnectionFactory is null)
            return;
        try
        {
            await using var conn = sqlConnectionFactory.Create();
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                IF OBJECT_ID(N'dbo.AuthOtpCodes', N'U') IS NOT NULL
                    UPDATE dbo.AuthOtpCodes SET is_consumed = 1
                    WHERE user_id = @UserId AND purpose = @Purpose AND is_consumed = 0;
                """;
            var pUser = cmd.CreateParameter();
            pUser.ParameterName = "@UserId";
            pUser.Value = userId;
            cmd.Parameters.Add(pUser);
            var pPurpose = cmd.CreateParameter();
            pPurpose.ParameterName = "@Purpose";
            pPurpose.Value = OtpPurpose.EmailVerification.ToString();
            cmd.Parameters.Add(pPurpose);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Could not consume pending verification OTPs for UserId={UserId}.", userId);
        }
    }

    private async Task CleanupPendingUserDataAsync(int userId, CancellationToken ct)
    {
        if (sqlConnectionFactory is null)
            return;
        try
        {
            await using var conn = sqlConnectionFactory.Create();
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                IF OBJECT_ID(N'dbo.AuthOtpCodes', N'U') IS NOT NULL
                    DELETE FROM dbo.AuthOtpCodes WHERE user_id = @UserId;
                IF OBJECT_ID(N'dbo.UserConsentLogs', N'U') IS NOT NULL
                    DELETE FROM dbo.UserConsentLogs WHERE user_id = @UserId;
                """;
            var param = cmd.CreateParameter();
            param.ParameterName = "@UserId";
            param.Value = userId;
            cmd.Parameters.Add(param);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Could not clean up dependent rows for pending UserId={UserId}.", userId);
        }
    }

    private Task<OtpIssueOutcome> IssueOtpAsync(int userId, string email, OtpPurpose purpose, CancellationToken ct)
        => otpStore is not null
            ? otpStore.IssueAsync(userId, email, purpose, ct)
            : Task.FromResult(otpService?.Issue(userId, email, purpose)
                ?? new OtpIssueOutcome(false, null, 5));

    private Task<OtpVerifyOutcome> VerifyOtpAsync(int userId, string email, OtpPurpose purpose, string? code, CancellationToken ct)
        => otpStore is not null
            ? otpStore.VerifyAndConsumeAsync(userId, email, purpose, code, ct)
            : Task.FromResult(otpService?.VerifyAndConsume(userId, email, purpose, code)
                ?? new OtpVerifyOutcome(false, "otp_unavailable", "OTP service is unavailable."));

    private string ResolveFrontendBaseUrl()
    {
        var configured = configuration["Frontend:BaseUrl"];
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.TrimEnd('/');
        return environment.IsDevelopment() ? "http://localhost:5173" : "https://availync.app";
    }

    private Task QueueOrSendEmailSafeAsync(string recipientEmail, EmailContent content, CancellationToken cancellationToken)
    {
        if (emailService is null || !emailService.IsDeliveryEnabled || string.IsNullOrWhiteSpace(recipientEmail))
            return Task.CompletedTask;
        if (backgroundEmailQueue is not null && backgroundEmailQueue.TryEnqueue(recipientEmail, content))
            return Task.CompletedTask;
        return SendEmailSafeAsync(recipientEmail, content, cancellationToken);
    }

    private async Task SendEmailSafeAsync(string recipientEmail, EmailContent content, CancellationToken cancellationToken)
    {
        if (emailService is null || !emailService.IsDeliveryEnabled || string.IsNullOrWhiteSpace(recipientEmail))
            return;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));
            await emailService.SendTemplatedAsync(recipientEmail, content, timeoutCts.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Non-fatal failure sending transactional email '{Subject}'.", content.Subject);
        }
    }

    private static bool IsValidEmailFormat(string value)
    {
        try
        {
            var addr = new System.Net.Mail.MailAddress(value);
            return string.Equals(addr.Address, value, StringComparison.OrdinalIgnoreCase);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private string[] GetAllowedOrigins() =>
        configuration.GetSection("Frontend:AllowedOrigins").Get<string[]>()
        ?? (environment.IsDevelopment() ? new[] { "http://localhost:5173" } : Array.Empty<string>());

    private bool TryNormalizeAllowedOrigin(string? rawOrigin, IReadOnlyList<string> allowedOrigins, out string normalizedOrigin)
    {
        normalizedOrigin = string.Empty;
        if (string.IsNullOrWhiteSpace(rawOrigin))
            return false;

        var trimmed = rawOrigin.Trim().TrimEnd('/');
        var exact = allowedOrigins.FirstOrDefault(o =>
            string.Equals(o.Trim().TrimEnd('/'), trimmed, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            normalizedOrigin = exact.Trim().TrimEnd('/');
            return true;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            return false;
        if (!string.IsNullOrEmpty(uri.UserInfo) ||
            !string.Equals(uri.GetLeftPart(UriPartial.Authority), trimmed, StringComparison.OrdinalIgnoreCase))
            return false;
        if (uri.Scheme != Uri.UriSchemeHttps && !(environment.IsDevelopment() && uri.Scheme == Uri.UriSchemeHttp))
            return false;

        if (uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && uri.Host.Length > 4)
        {
            var apexHost = uri.Host[4..];
            var portPart = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
            var apexOrigin = $"{uri.Scheme}://{apexHost}{portPart}";
            var allowedApex = allowedOrigins.FirstOrDefault(o =>
                string.Equals(o.Trim().TrimEnd('/'), apexOrigin, StringComparison.OrdinalIgnoreCase));
            if (allowedApex is not null)
            {
                normalizedOrigin = allowedApex.Trim().TrimEnd('/');
                return true;
            }
        }

        return false;
    }

    private static string NormalizeTermsVersion(string? version) =>
        string.Equals(version?.Trim(), AuthConstants.CurrentTermsVersion, StringComparison.Ordinal)
            ? AuthConstants.CurrentTermsVersion
            : AuthConstants.CurrentTermsVersion;

    private static string? GetSafeAvatarUrl(string? value) =>
        value is { Length: <= 500 } && Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps ? uri.ToString() : null;

    private bool GoogleIsConfigured() =>
        !string.IsNullOrWhiteSpace(configuration["Authentication:Google:ClientId"]) &&
        !string.IsNullOrWhiteSpace(configuration["Authentication:Google:ClientSecret"]);

    public sealed record GoogleAuthRequest(bool AcceptTerms, string? ReturnOrigin = null, string? TermsVersion = null);
    public sealed record RegisterRequest(string DisplayName, string Email, string Password, string ConfirmPassword, bool AcceptTerms, string? TermsVersion = null);
    public sealed record LoginRequest(string Email, string Password, bool RememberMe = false);
    public sealed record SetPasswordRequest(string NewPassword, string ConfirmPassword);
    public sealed record AcceptTermsRequest(bool AcceptTerms, string? TermsVersion = null);
    public sealed record ConfirmEmailRequest(int UserId, string Token);
    public sealed record EmailOtpRequest(string Email);
    public sealed record VerifyEmailOtpRequest(string Email, string Code);
    public sealed record VerifyLoginOtpRequest(string Email, string Code, bool RememberMe = false);
    public sealed record RequestEmailChangeRequest(string NewEmail, string? CurrentPassword = null, string? CurrentEmailCode = null);
    public sealed record ConfirmEmailChangeRequest(string NewEmail, string Code);
}

// Implements customer and provider auth, session probing, Google OAuth, OTP verification, email-change re-authentication, and MFA-preserving sign-in refresh.
