using System.Security.Claims;

namespace Availync.Api.Auth;

public sealed class CurrentUser(
    IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal =>
        httpContextAccessor.HttpContext?.User;

    public int? UserId
    {
        get
        {
            var id = Principal?.FindFirstValue(
                ClaimTypes.NameIdentifier)
                ?? Principal?.FindFirstValue("sub");

            return int.TryParse(id, out var userId)
                ? userId
                : null;
        }
    }

    public string? Email =>
        Principal?.FindFirstValue(ClaimTypes.Email);

    public bool IsAuthenticated =>
        Principal?.Identity?.IsAuthenticated == true;

    public IEnumerable<string> Roles =>
        Principal?.FindAll(ClaimTypes.Role)
            .Select(claim => claim.Value)
            .Distinct(StringComparer.Ordinal)
        ?? Enumerable.Empty<string>();

    public int RequireUserId()
    {
        return UserId
            ?? throw new UnauthorizedAccessException(
                "User is not authenticated.");
    }
}
