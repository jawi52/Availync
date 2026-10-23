using Microsoft.AspNetCore.Identity;

namespace Availync.Identity;

public class ApplicationUser : IdentityUser<int>
{
    public string DisplayName { get; set; } = "";
    public string? AvatarUrl { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? TermsAcceptedAtUtc { get; set; }
}

public class ApplicationRole : IdentityRole<int>
{
    public ApplicationRole() { }
    public ApplicationRole(string name) : base(name) { }
}
