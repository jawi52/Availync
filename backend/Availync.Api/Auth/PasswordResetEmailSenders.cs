using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Availync.Api.Auth;

public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public string Provider { get; set; } = "Console";
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? User { get; set; }
    public string? Password { get; set; }
    public string? FromAddress { get; set; }
    public string FromName { get; set; } = "Availync";
}

/// <summary>
/// Development-only sender. Reset links are intentionally visible only in the console.
/// Never register this implementation for a public deployment.
/// </summary>
public sealed class ConsoleAuthEmailSender(
    ILogger<ConsoleAuthEmailSender> logger) :
    IEmailSender,
    IPasswordResetEmailSender
{
    public Task SendConfirmationEmailAsync(
        string email,
        string displayName,
        string confirmationLink,
        CancellationToken cancellationToken = default)
    {
        logger.LogInformation(
            "DEVELOPMENT confirmation link for {Email}: {ConfirmationLink}",
            email,
            confirmationLink);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetEmailAsync(
        string email,
        string displayName,
        string resetLink,
        CancellationToken cancellationToken = default)
    {
        logger.LogInformation(
            "DEVELOPMENT password-reset link for {Email}: {ResetLink}",
            email,
            resetLink);
        return Task.CompletedTask;
    }
}

/// <summary>
/// MailKit-backed sender shared by confirmation and password-reset workflows.
/// Credentials are supplied only through configuration/user-secrets/environment variables.
/// </summary>
public sealed class SmtpAuthEmailSender(
    IOptions<EmailOptions> options) :
    IEmailSender,
    IPasswordResetEmailSender
{
    public Task SendConfirmationEmailAsync(
        string email,
        string displayName,
        string confirmationLink,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            email,
            "Confirm your Availync email",
            $"<p>Hello {System.Net.WebUtility.HtmlEncode(displayName)},</p>" +
            $"<p>Confirm your email address: <a href=\"{System.Net.WebUtility.HtmlEncode(confirmationLink)}\">Confirm email</a></p>",
            cancellationToken);

    public Task SendPasswordResetEmailAsync(
        string email,
        string displayName,
        string resetLink,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            email,
            "Reset your Availync password",
            $"<p>Hello {System.Net.WebUtility.HtmlEncode(displayName)},</p>" +
            $"<p>Use this link to reset your password: <a href=\"{System.Net.WebUtility.HtmlEncode(resetLink)}\">Reset password</a></p>" +
            "<p>If you did not request this, you can ignore this email.</p>",
            cancellationToken);

    private async Task SendAsync(
        string recipient,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;

        if (string.IsNullOrWhiteSpace(settings.Host) ||
            settings.Port <= 0 ||
            string.IsNullOrWhiteSpace(settings.User) ||
            string.IsNullOrWhiteSpace(settings.Password) ||
            string.IsNullOrWhiteSpace(settings.FromAddress))
        {
            throw new InvalidOperationException(
                "SMTP settings are incomplete. Configure Email:Host, Port, User, Password and FromAddress.");
        }

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        using var client = new SmtpClient();
        await client.ConnectAsync(
            settings.Host,
            settings.Port,
            SecureSocketOptions.Auto,
            cancellationToken);
        await client.AuthenticateAsync(
            settings.User,
            settings.Password,
            cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}
