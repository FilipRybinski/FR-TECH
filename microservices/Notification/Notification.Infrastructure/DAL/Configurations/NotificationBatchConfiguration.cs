using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Notification.Core.Entities;

namespace Notification.Infrastructure.DAL.Configurations;

internal sealed class NotificationBatchConfiguration : IEntityTypeConfiguration<NotificationBatch>
{
    public void Configure(EntityTypeBuilder<NotificationBatch> builder)
    {
        builder.ToTable("NotificationBatches");
        builder.Property(b => b.Id).ValueGeneratedNever();
        builder.Property(b => b.Title).HasMaxLength(NotificationItem.TitleMaxLength);
        builder.Property(b => b.CreatedByEmail).HasMaxLength(NotificationItem.AuthorEmailMaxLength);

        // "Wysłane", newest first.
        builder.HasIndex(b => b.CreatedAt);
    }
}
