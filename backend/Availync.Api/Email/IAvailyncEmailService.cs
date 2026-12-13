using Availync.Api.Auth;

namespace Availync.Api.Email;

public interface IAvailyncEmailService : IEmailSender, IPasswordResetEmailSender
{
    bool IsDeliveryEnabled { get; }
    Task SendTemplatedAsync(string recipientEmail, EmailContent content, CancellationToken cancellationToken = default);
}
