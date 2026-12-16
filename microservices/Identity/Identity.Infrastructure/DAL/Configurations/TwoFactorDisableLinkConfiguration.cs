using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class TwoFactorDisableLinkConfiguration : IEntityTypeConfiguration<TwoFactorDisableLink>
{
    public void Configure(EntityTypeBuilder<TwoFactorDisableLink> builder)
    {
        // Not an action token: it does not depend on the account stamp, so a "To nie ja" link survives a password change.
        builder.ToTable("TwoFactorDisableLinks");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(l => l.SecretHash).HasMaxLength(TwoFactorDisableLink.HashLength);
        builder.HasIndex(l => l.SecretHash).IsUnique().HasFilter("\"SecretHash\" IS NOT NULL");
        builder.HasIndex(l => new { l.UserId, l.Kind, l.CreatedAt });
        builder.HasIndex(l => l.ExpiresAt);

        builder.HasOne<_Identity>()
            .WithMany()
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
