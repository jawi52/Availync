using System.Text;
using Availync.Api.Email;
using Availync.Identity;
using Microsoft.AspNetCore.Identity;

namespace Availync.Api.Auth;

public sealed class PasswordResetService(
    UserManager<ApplicationUser> users,
    IPasswordResetEmailSender emailSender,
    IConfiguration configuration,
    ILogger<PasswordResetService> logger,
    OtpService? otpService = null,
    IAvailyncEmailService? availyncEmail = null,
    IOtpStore? otpStore = null)
{
    public async Task SendResetLinkIfEligibleAsync(
        string email,
        CancellationToken cancellationToken = default,
        string? fallbackOrigin = null)
    {
        try
        {
            var trimmed = email.Trim();
            var user = await users.FindByEmailAsync(trimmed);

            if (user is null || !user.IsActive || !user.EmailConfirmed || await users.IsInRoleAsync(user, "Admin"))
                return;

            string token = await users.GeneratePasswordResetTokenAsync(user);
            string encodedToken = EncodeToken(token);

            string? baseUrl = ResolveBaseUrl(fallbackOrigin);
            string? link = string.IsNullOrWhiteSpace(baseUrl)
                ? null
                : $"{baseUrl}/reset-password?userId={Uri.EscapeDataString(user.Id.ToString())}&token={Uri.EscapeDataString(encodedToken)}";

            var recipientEmail = user.Email ?? trimmed;

            if (availyncEmail is not null && otpService is not null)
            {
                var otp = await (otpStore?.IssueAsync(user.Id, recipientEmail, OtpPurpose.PasswordReset, cancellationToken)
                    ?? Task.FromResult(otpService.Issue(user.Id, recipientEmail, OtpPurpose.PasswordReset)));
                if (!otp.Issued || string.IsNullOrWhiteSpace(otp.Code))
                {
                    logger.LogInformation("Password-reset OTP resend cooldown active for UserId={UserId}.", user.Id);
                    return;
                }

                var content = AvailyncEmailTemplates.BuildPasswordResetEmail(
                    user.DisplayName,
                    otp.Code,
                    otp.ExpiryMinutes,
                    link);
                await availyncEmail.SendTemplatedAsync(recipientEmail, content, cancellationToken);
                return;
            }

            if (string.IsNullOrWhiteSpace(link))
                throw new InvalidOperationException("Frontend:BaseUrl is not configured.");

            await emailSender.SendPasswordResetEmailAsync(
                recipientEmail,
                user.DisplayName,
                link,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Password-reset email delivery failed.");
        }
    }

    public async Task<PasswordResetOutcome> ResetAsync(
        ResetPasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.UserId <= 0 ||
            string.IsNullOrWhiteSpace(request.Token) ||
            string.IsNullOrEmpty(request.NewPassword) ||
            request.NewPassword != request.ConfirmPassword)
        {
            return PasswordResetOutcome.InvalidRequest;
        }

        var user = await users.FindByIdAsync(request.UserId.ToString());

        if (user is null || !user.IsActive || !user.EmailConfirmed || await users.IsInRoleAsync(user, "Admin"))
            return PasswordResetOutcome.InvalidRequest;

        if (await users.IsLockedOutAsync(user))
            return PasswordResetOutcome.InvalidRequest;

        string token;
        try
        {
            token = DecodeToken(request.Token);
        }
        catch (FormatException)
        {
            return PasswordResetOutcome.InvalidRequest;
        }

        var reset = await users.ResetPasswordAsync(
            user,
            token,
            request.NewPassword);

        if (!reset.Succeeded)
            return PasswordResetOutcome.InvalidRequest;

        var stamp = await users.UpdateSecurityStampAsync(user);
        if (!stamp.Succeeded)
            return PasswordResetOutcome.SecurityStampUpdateFailed;

        await NotifyPasswordChangedSafeAsync(user, cancellationToken);
        return PasswordResetOutcome.Succeeded;
    }

    public async Task<PasswordResetOutcome> ResetWithOtpAsync(
        ResetPasswordWithOtpRequest request,
        CancellationToken cancellationToken = default)
    {
        if (otpService is null ||
            string.IsNullOrWhiteSpace(request.Email) ||
            string.IsNullOrWhiteSpace(request.Code) ||
            string.IsNullOrEmpty(request.NewPassword) ||
            request.NewPassword != request.ConfirmPassword)
        {
            return PasswordResetOutcome.InvalidRequest;
        }

        var trimmed = request.Email.Trim();
        var user = await users.FindByEmailAsync(trimmed);
        if (user is null || !user.IsActive || !user.EmailConfirmed || await users.IsInRoleAsync(user, "Admin"))
            return PasswordResetOutcome.InvalidRequest;

        if (await users.IsLockedOutAsync(user))
            return PasswordResetOutcome.InvalidRequest;

        var verify = await (otpStore?.VerifyAndConsumeAsync(user.Id, user.Email ?? trimmed, OtpPurpose.PasswordReset, request.Code, cancellationToken)
            ?? Task.FromResult(otpService.VerifyAndConsume(user.Id, user.Email ?? trimmed, OtpPurpose.PasswordReset, request.Code)));
        if (!verify.Succeeded)
        {
            await users.AccessFailedAsync(user);
            return PasswordResetOutcome.InvalidRequest;
        }

        await users.ResetAccessFailedCountAsync(user);

        var identityResetToken = await users.GeneratePasswordResetTokenAsync(user);
        var reset = await users.ResetPasswordAsync(user, identityResetToken, request.NewPassword);
        if (!reset.Succeeded)
            return PasswordResetOutcome.InvalidRequest;

        var stamp = await users.UpdateSecurityStampAsync(user);
        if (!stamp.Succeeded)
            return PasswordResetOutcome.SecurityStampUpdateFailed;

        await NotifyPasswordChangedSafeAsync(user, cancellationToken);
        return PasswordResetOutcome.Succeeded;
    }

    private async Task NotifyPasswordChangedSafeAsync(ApplicationUser user, CancellationToken ct)
    {
        if (availyncEmail is null || string.IsNullOrWhiteSpace(user.Email))
            return;
        try
        {
            var baseUrl = ResolveBaseUrl(null) ?? "https://availync.app";
            var content = AvailyncEmailTemplates.BuildPasswordChangedEmail(
                user.DisplayName,
                DateTimeOffset.UtcNow,
                $"{baseUrl}/account/security");
            await availyncEmail.SendTemplatedAsync(user.Email, content, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not send password-changed confirmation email for UserId={UserId}.", user.Id);
        }
    }

    private string? ResolveBaseUrl(string? fallbackOrigin) =>
        configuration["Frontend:BaseUrl"]?.TrimEnd('/')
        ?? configuration.GetSection("Frontend:AllowedOrigins").Get<string[]>()?.FirstOrDefault()?.TrimEnd('/')
        ?? fallbackOrigin?.TrimEnd('/');

    internal static string EncodeToken(string token) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(token))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    internal static string DecodeToken(string token)
    {
        string normalized = token.Replace('-', '+').Replace('_', '/');
        normalized = normalized.PadRight(
            normalized.Length + (4 - normalized.Length % 4) % 4, '=');

        return Encoding.UTF8.GetString(Convert.FromBase64String(normalized));
    }
}

// Coordinates password-reset link and OTP flows for non-admin accounts with lockout tracking and security-stamp rotation.
