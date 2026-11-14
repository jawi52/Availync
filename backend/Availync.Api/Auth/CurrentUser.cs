using System.Security.Claims;

namespace Availync.Api.Auth;

public sealed class CurrentUser(
    IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal =>
        httpContextAccessor.HttpContext?.User;

    public string? Id =>
        Principal?.FindFirstValue(ClaimTypes.NameIdentifier);

    public string? Email =>
        Principal?.FindFirstValue(ClaimTypes.Email);

    public bool IsAuthenticated =>
        Principal?.Identity?.IsAuthenticated == true;

    public IEnumerable<string> Roles =>
        Principal?.FindAll(ClaimTypes.Role)
            .Select(claim => claim.Value)
            .Distinct(StringComparer.Ordinal)
        ?? Enumerable.Empty<string>();
}