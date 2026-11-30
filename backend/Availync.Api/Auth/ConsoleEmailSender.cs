namespace Availync.Api.Auth;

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
