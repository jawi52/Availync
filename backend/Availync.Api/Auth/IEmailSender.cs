namespace Availync.Api.Auth;

public interface IEmailSender
{
    Task SendConfirmationEmailAsync(
        string email,
        string displayName,
        string confirmationLink,
        CancellationToken cancellationToken = default);
}
