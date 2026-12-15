using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class AdminAuditEntryConfiguration : IEntityTypeConfiguration<AdminAuditEntry>
{
    public void Configure(EntityTypeBuilder<AdminAuditEntry> builder)
    {
        builder.ToTable("AdminAuditEntries");
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Action).HasMaxLength(AdminAuditEntry.ActionMaxLength);
        builder.Property(e => e.ActorEmail).HasMaxLength(AdminAuditEntry.ActorEmailMaxLength);
        builder.Property(e => e.DetailsJson).HasColumnType("jsonb");

        // "Historia zmian" of one account, newest first.
        builder.HasIndex(e => new { e.TargetUserId, e.At, e.Id });

        // The history goes with the account when it is removed for good. No key to the actor: an administrator's
        // entries stay readable (with the copied address) after their own account is gone.
        builder.HasOne<_Identity>()
            .WithMany()
            .HasForeignKey(e => e.TargetUserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
