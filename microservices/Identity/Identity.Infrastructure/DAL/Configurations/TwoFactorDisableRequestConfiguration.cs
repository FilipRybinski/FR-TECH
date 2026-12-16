using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class TwoFactorDisableRequestConfiguration : IEntityTypeConfiguration<TwoFactorDisableRequest>
{
    public void Configure(EntityTypeBuilder<TwoFactorDisableRequest> builder)
    {
        builder.ToTable("TwoFactorDisableRequests");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Mode).HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.CancelReason).HasMaxLength(TwoFactorDisableRequest.CancelReasonMaxLength);

        // One pending request per account: the database refuses a second one, whatever the callers do.
        builder.HasIndex(r => r.UserId).IsUnique().HasFilter("\"State\" = 'Pending'").HasDatabaseName("UX_TwoFactorDisableRequests_Pending");

        // The executor's lookup and the history of an account (cooldown, limit per period).
        builder.HasIndex(r => new { r.State, r.DeadlineAt });
        builder.HasIndex(r => new { r.UserId, r.CreatedAt });

        builder.HasOne<_Identity>()
            .WithMany()
            .HasForeignKey(r => r.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
