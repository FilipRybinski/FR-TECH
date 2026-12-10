using Mailer.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Mailer.Infrastructure.DAL.Configurations;

internal sealed class MailgunDeliveryConfiguration : IEntityTypeConfiguration<MailgunDelivery>
{
    public void Configure(EntityTypeBuilder<MailgunDelivery> builder)
    {
        builder.ToTable("MailgunDeliveries", table => table.HasCheckConstraint(
            "CK_MailgunDeliveries_Status", """
                "Status" IN ('delivered', 'temporary_fail', 'permanent_fail')
                """));
        builder.HasKey(delivery => delivery.Id);
        builder.Property(delivery => delivery.Id).ValueGeneratedNever();
        builder.Property(delivery => delivery.EventKey).HasMaxLength(64);
        builder.Property(delivery => delivery.ReplayTokenHash).HasMaxLength(64);
        builder.Property(delivery => delivery.Recipient).HasMaxLength(260);
        builder.Property(delivery => delivery.Status).HasMaxLength(20);
        builder.HasIndex(delivery => delivery.ReplayTokenHash).IsUnique();
        builder.HasIndex(delivery => delivery.EventKey).IsUnique();
        builder.HasIndex(delivery => new { delivery.OccurredAt, delivery.Id });
    }
}
