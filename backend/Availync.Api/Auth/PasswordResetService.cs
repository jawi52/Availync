using System.Text;
using Availync.Identity;
using Microsoft.AspNetCore.Identity;

namespace Availync.Api.Auth;

/// <summary>
/// Coordinates Identity password-reset tokens and delivery.
/// Tokens are never logged; the generic public response is owned by the controller.
/// </summary>
public sealed class PasswordResetService(
    UserManager<ApplicationUser> users,
    IPasswordResetEmailSender emailSender,
    IConfiguration configuration,
    ILogger<PasswordResetService> logger)
{
    public async Task SendResetLinkIfEligibleAsync(
        string email,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var user = await users.FindByEmailAsync(email.Trim());

            if (user is null || !user.IsActive || !user.EmailConfirmed)
                return;

            string token = await users.GeneratePasswordResetTokenAsync(user);
            string encodedToken = EncodeToken(token);

            string baseUrl = configuration["Frontend:BaseUrl"]?.TrimEnd('/')
                ?? throw new InvalidOperationException(
                    "Frontend:BaseUrl is not configured.");

            string link =
                $"{baseUrl}/reset-password" +
                $"?userId={Uri.EscapeDataString(user.Id.ToString())}" +
                $"&token={Uri.EscapeDataString(encodedToken)}";

            await emailSender.SendPasswordResetEmailAsync(
                user.Email ?? email,
                user.DisplayName,
                link,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Keep account existence and delivery failures out of the public response.
            logger.LogError("Password-reset email delivery failed.");
        }
    }

    public async Task<PasswordResetOutcome> ResetAsync(
        ResetPasswordRequest request)
    {
        if (request.UserId <= 0 ||
            string.IsNullOrWhiteSpace(request.Token) ||
            string.IsNullOrEmpty(request.NewPassword) ||
            request.NewPassword != request.ConfirmPassword)
        {
            return PasswordResetOutcome.InvalidRequest;
        }

        var user = await users.FindByIdAsync(request.UserId.ToString());

        if (user is null || !user.IsActive || !user.EmailConfirmed)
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

        // Identity validates token purpose, user, security stamp and expiry.
        var reset = await users.ResetPasswordAsync(
            user,
            token,
            request.NewPassword);

        if (!reset.Succeeded)
            return PasswordResetOutcome.InvalidRequest;

        // Explicitly rotate the stamp so cookies on other devices become invalid.
        var stamp = await users.UpdateSecurityStampAsync(user);

        return stamp.Succeeded
            ? PasswordResetOutcome.Succeeded
            : PasswordResetOutcome.SecurityStampUpdateFailed;
    }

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
