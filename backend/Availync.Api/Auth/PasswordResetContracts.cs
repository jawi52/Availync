namespace Availync.Api.Auth;

public sealed record ForgotPasswordRequest(string Email);

public sealed record ResetPasswordRequest(
    int UserId,
    string Token,
    string NewPassword,
    string ConfirmPassword);

public interface IPasswordResetEmailSender
{
    Task SendPasswordResetEmailAsync(
        string email,
        string displayName,
        string resetLink,
        CancellationToken cancellationToken = default);
}

public enum PasswordResetOutcome
{
    Succeeded,
    InvalidRequest,
    SecurityStampUpdateFailed
}
