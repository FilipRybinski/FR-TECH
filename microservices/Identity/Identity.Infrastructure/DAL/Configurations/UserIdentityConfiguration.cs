using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class UserIdentityConfiguration : IEntityTypeConfiguration<_Identity>
{
    public void Configure(EntityTypeBuilder<_Identity> builder)
    {
        // Ids are generated in code (Guid v7), never by the database.
        builder.Property(i => i.Id).ValueGeneratedNever();

        // Soft deletion (decision D3): a deleted account is invisible to every query of the application (sign-in,
        // session, other services); only the admin panel and the purge job read it, with IgnoreQueryFilters.
        builder.HasQueryFilter(i => i.DeletedAt == null);

        // Sign-in and the "already in use" check look users up by e-mail; the unique index makes
        // those lookups index scans and stops duplicates from concurrent sign-ups. Deleted accounts keep their
        // address until they are removed for good, so it cannot be registered again during the retention.
        builder.HasIndex(i => i.Email).IsUnique();
        builder.Property(i => i.GoogleSubject).HasMaxLength(255);
        builder.HasIndex(i => i.GoogleSubject).IsUnique();

        builder.Property(i => i.GoogleEmail).HasMaxLength(_Identity.EmailMaxLength);
        builder.Property(i => i.PendingEmail).HasMaxLength(_Identity.EmailMaxLength);
        // Encrypted with Data Protection: base64url of the payload, far below this limit.
        builder.Property(i => i.TwoFactorSecret).HasMaxLength(1024);
        builder.Property(i => i.TwoFactorPendingSecret).HasMaxLength(1024);
        builder.Ignore(i => i.IsTwoFactorEnabled);
        builder.Ignore(i => i.IsDeactivated);
        builder.Ignore(i => i.IsDeletedBySelf);

        builder.HasMany(i => i.RecoveryCodes)
            .WithOne()
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(i => i.TermsVersion).HasMaxLength(32);
        builder.Property(i => i.BlockReason).HasMaxLength(_Identity.BlockReasonMaxLength);

        // Admin list: newest first with a keyset cursor.
        builder.HasIndex(i => new { i.CreatedAt, i.Id });
        // Services starting up read the access changes of the last token lifetime (decision D2).
        builder.HasIndex(i => i.AccessChangedAt);
        // Purge job: accounts deleted before the retention.
        builder.HasIndex(i => i.DeletedAt);

        // Deleting a role must not delete its users.
        builder.HasOne(i => i.Role)
            .WithMany(r => r.Identities)
            .HasForeignKey(i => i.RoleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(i => i.DeniedModules)
            .WithOne()
            .HasForeignKey(m => m.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
