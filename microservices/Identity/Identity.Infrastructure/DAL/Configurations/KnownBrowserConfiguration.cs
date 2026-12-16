using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class KnownBrowserConfiguration : IEntityTypeConfiguration<KnownBrowser>
{
    public void Configure(EntityTypeBuilder<KnownBrowser> builder)
    {
        builder.ToTable("KnownBrowsers");
        // One row per account and browser; also the lookup of "has this account used this browser".
        builder.HasKey(b => new { b.UserId, b.BrowserHash });
        builder.Property(b => b.BrowserHash).HasMaxLength(KnownBrowser.HashLength);

        builder.Property(b => b.TrustLabel).HasMaxLength(KnownBrowser.TrustLabelLength);

        // The clean-up of browsers that were not seen for a long time.
        builder.HasIndex(b => b.LastSeenAt);

        builder.HasOne<_Identity>()
            .WithMany()
            .HasForeignKey(b => b.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
