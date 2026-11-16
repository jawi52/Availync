namespace Availync.Api.Auth;

public interface ICurrentUser
{
    string? Id { get; }
    string? Email { get; }
    bool IsAuthenticated { get; }
    IEnumerable<string> Roles { get; }
}