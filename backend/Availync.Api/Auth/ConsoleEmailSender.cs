namespace Availync.Api.Auth;

/// <summary>
/// Development-only email sender.
/// Production must register a provider-specific IEmailSender.
/// </summary>
public sealed class ConsoleEmailSender(
    ILogger<ConsoleEmailSender> logger) : IEmailSender
{
    public Task SendConfirmationEmailAsync(
        string email,
        string displayName,
        string confirmationLink,
        CancellationToken cancellationToken = default)
    {
        logger.LogInformation(
            "Development confirmation email for {Email} ({DisplayName}): {ConfirmationLink}",
            email,
            displayName,
            confirmationLink);

        return Task.CompletedTask;
    }
}