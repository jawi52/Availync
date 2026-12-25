using Availync.Api.Email;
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
    public bool UseStartTls { get; set; } = true;
    public string? User { get; set; }
    public string? Password { get; set; }
    public string? FromAddress { get; set; }
    public string FromName { get; set; } = "Availync";
    public string? ReplyToAddress { get; set; }
}

public sealed class ConsoleAuthEmailSender(
    ILogger<ConsoleAuthEmailSender> logger) :
    IAvailyncEmailService
{
    public bool IsDeliveryEnabled => true;

    public Task SendConfirmationEmailAsync(
        string email,
        string displayName,
        string confirmationLink,
        CancellationToken cancellationToken = default)
    {
        logger.LogInformation("DEV confirmation email prepared for {Email}.", email);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetEmailAsync(
        string email,
        string displayName,
        string resetLink,
        CancellationToken cancellationToken = default)
    {
        logger.LogInformation("DEV password-reset email prepared for {Email}.", email);
        return Task.CompletedTask;
    }

    public Task SendTemplatedAsync(
        string recipientEmail,
        EmailContent content,
        CancellationToken cancellationToken = default)
    {
        logger.LogInformation("DEV transactional email for {Recipient}: Subject={Subject}", recipientEmail, content.Subject);
        return Task.CompletedTask;
    }
}

public sealed class SmtpAuthEmailSender(
    IOptions<EmailOptions> options,
    IConfiguration? configuration = null,
    ILogger<SmtpAuthEmailSender>? logger = null) :
    IAvailyncEmailService
{
    public bool IsDeliveryEnabled => true;

    public Task SendConfirmationEmailAsync(
        string email,
        string displayName,
        string confirmationLink,
        CancellationToken cancellationToken = default)
    {
        var baseUrl = ResolveBaseUrl();
        var content = string.IsNullOrWhiteSpace(confirmationLink)
            ? AvailyncEmailTemplates.BuildWelcomeEmail(displayName, baseUrl)
            : AvailyncEmailTemplates.BuildEmailVerificationOtpEmail(displayName, otpCode: string.Empty, expiryMinutes: 60, verificationLink: confirmationLink);
        return SendTemplatedAsync(email, content, cancellationToken);
    }

    public Task SendPasswordResetEmailAsync(
        string email,
        string displayName,
        string resetLink,
        CancellationToken cancellationToken = default)
    {
        var content = AvailyncEmailTemplates.BuildPasswordResetEmail(
            displayName,
            otpCode: string.Empty,
            expiryMinutes: 60,
            resetLink: resetLink);
        return SendTemplatedAsync(email, content, cancellationToken);
    }

    public async Task SendTemplatedAsync(
        string recipientEmail,
        EmailContent content,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        ValidateSmtpOptions(settings);

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress!));
        var replyTo = string.IsNullOrWhiteSpace(settings.ReplyToAddress)
            ? settings.FromAddress
            : settings.ReplyToAddress;
        if (!string.IsNullOrWhiteSpace(replyTo))
            message.ReplyTo.Add(MailboxAddress.Parse(replyTo));

        message.To.Add(MailboxAddress.Parse(recipientEmail.Trim()));
        message.Subject = content.Subject;
        message.Body = new BodyBuilder
        {
            HtmlBody = content.HtmlBody,
            TextBody = content.TextBody
        }.ToMessageBody();

        using var client = new SmtpClient { Timeout = 15_000 };
        var socketOptions = settings.UseStartTls
            ? (settings.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls)
            : SecureSocketOptions.Auto;

        try
        {
            await client.ConnectAsync(
                settings.Host!,
                settings.Port,
                socketOptions,
                cancellationToken);
            await client.AuthenticateAsync(
                settings.User!,
                settings.Password!,
                cancellationToken);
            await client.SendAsync(message, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);

            logger?.LogInformation(
                "Transactional email accepted by SMTP server {Host}:{Port} Subject={Subject}",
                settings.Host,
                settings.Port,
                content.Subject);
        }
        catch (SmtpCommandException ex)
        {
            logger?.LogError(ex,
                "SMTP command failed on {Host}:{Port} StatusCode={StatusCode} ErrorCode={ErrorCode} Subject={Subject}",
                settings.Host,
                settings.Port,
                ex.StatusCode,
                ex.ErrorCode,
                content.Subject);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogError(ex,
                "SMTP delivery failed on {Host}:{Port} ExceptionType={ExceptionType} Subject={Subject}",
                settings.Host,
                settings.Port,
                ex.GetType().Name,
                content.Subject);
            throw;
        }
    }

    private string ResolveBaseUrl() =>
        configuration?["Frontend:BaseUrl"]?.TrimEnd('/')
        ?? configuration?.GetSection("Frontend:AllowedOrigins").Get<string[]>()?.FirstOrDefault()?.TrimEnd('/')
        ?? "https://availync.app";

    public static void ValidateSmtpOptions(EmailOptions settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Host) ||
            settings.Port <= 0 ||
            string.IsNullOrWhiteSpace(settings.User) ||
            string.IsNullOrWhiteSpace(settings.Password) ||
            string.IsNullOrWhiteSpace(settings.FromAddress))
        {
            throw new InvalidOperationException(
                "SMTP settings are incomplete. Configure Email:Host, Port, User, Password and FromAddress.");
        }
    }
}

public sealed class DisabledAuthEmailSender(
    ILogger<DisabledAuthEmailSender> logger) :
    IAvailyncEmailService
{
    public bool IsDeliveryEnabled => false;

    public Task SendConfirmationEmailAsync(
        string email,
        string displayName,
        string confirmationLink,
        CancellationToken cancellationToken = default)
    {
        logger.LogWarning("Email delivery is disabled (Email:Provider=Disabled); confirmation email was not sent.");
        return Task.CompletedTask;
    }

    public Task SendPasswordResetEmailAsync(
        string email,
        string displayName,
        string resetLink,
        CancellationToken cancellationToken = default)
    {
        logger.LogWarning("Email delivery is disabled (Email:Provider=Disabled); password reset email was not sent.");
        return Task.CompletedTask;
    }

    public Task SendTemplatedAsync(
        string recipientEmail,
        EmailContent content,
        CancellationToken cancellationToken = default)
    {
        logger.LogWarning("Email delivery is disabled (Email:Provider=Disabled); email ({Subject}) skipped.", content.Subject);
        return Task.CompletedTask;
    }
}
