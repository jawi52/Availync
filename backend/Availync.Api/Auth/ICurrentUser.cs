namespace Availync.Api.Auth;

public interface ICurrentUser
{
    int? UserId { get; }

    string? Email { get; }

    bool IsAuthenticated { get; }

    IEnumerable<string> Roles { get; }

    int RequireUserId();
}
