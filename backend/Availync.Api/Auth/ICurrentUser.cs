namespace Availync.Api.Auth;

/// <summary>
/// Provides the identity of the currently authenticated user.
/// User IDs are integers because ApplicationUser uses IdentityUser<int>.
/// Never accept a user ID from the client for ownership decisions.
/// </summary>
public interface ICurrentUser
{
    int? UserId { get; }

    string? Email { get; }

    bool IsAuthenticated { get; }

    IEnumerable<string> Roles { get; }

    int RequireUserId();
}