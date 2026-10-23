using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Availync.Identity;

public class AvailyncIdentityDbContext
    : IdentityDbContext<ApplicationUser, ApplicationRole, int>
{
    public AvailyncIdentityDbContext(DbContextOptions<AvailyncIdentityDbContext> options)
        : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(e =>
        {
            e.Property(u => u.DisplayName).HasMaxLength(100).IsRequired();
            e.Property(u => u.AvatarUrl).HasMaxLength(500);
            e.Property(u => u.CreatedAtUtc).HasPrecision(3);
            e.Property(u => u.TermsAcceptedAtUtc).HasPrecision(3);
        });
    }
}
