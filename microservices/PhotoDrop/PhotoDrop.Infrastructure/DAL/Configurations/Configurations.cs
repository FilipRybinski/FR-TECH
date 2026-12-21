using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Storage;

namespace PhotoDrop.Infrastructure.DAL.Configurations;

internal sealed class PhotoEventConfiguration : IEntityTypeConfiguration<PhotoEvent>
{
    public void Configure(EntityTypeBuilder<PhotoEvent> builder)
    {
        builder.ToTable("Events", t =>
        {
            t.HasCheckConstraint("CK_Events_PerDeviceLimit", "\"PerDeviceLimit\" IS NULL OR \"PerDeviceLimit\" > 0");
            t.HasCheckConstraint("CK_Events_ClosedAt", "\"Status\" = 'Active' OR \"ClosedAt\" IS NOT NULL");
        });
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Name).HasMaxLength(PhotoEvent.NameMaxLength);
        builder.Property(e => e.OrganizerLabel).HasMaxLength(PhotoEvent.OrganizerLabelMaxLength);
        builder.Property(e => e.Greeting).HasMaxLength(PhotoEvent.GreetingMaxLength);
        builder.Property(e => e.CoverFileId).HasMaxLength(512);
        builder.Property(e => e.Code).HasMaxLength(16);
        builder.Property(e => e.PinHash).HasMaxLength(200);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(e => e.GuestNameMode).HasConversion<string>().HasMaxLength(16);
        // Optimistic concurrency on Postgres' xmin: two closes or a close racing an upload cannot overwrite each other.
        builder.Property(e => e.RowVersion).IsRowVersion();

        builder.HasIndex(e => e.Code).IsUnique();
        builder.HasIndex(e => new { e.OwnerUserId, e.Status, e.CreatedAt });
        builder.HasIndex(e => new { e.Status, e.ClosesAt });
        // The reminder job reads only the few collections that wait for their reminder.
        builder.HasIndex(e => e.ClosesAt).HasDatabaseName("IX_Events_ClosesAt_EndReminderDue")
            .HasFilter("\"EndReminderEnabled\" AND \"EndReminderSentAt\" IS NULL");

        builder.HasOne(e => e.Storage)
            .WithOne()
            .HasForeignKey<EventStorage>(s => s.EventId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.Storage).AutoInclude();
    }
}

internal sealed class EventStorageConfiguration : IEntityTypeConfiguration<EventStorage>
{
    public void Configure(EntityTypeBuilder<EventStorage> builder)
    {
        builder.ToTable("EventStorages");
        builder.HasKey(s => s.EventId);
        builder.Ignore(s => s.CredentialsKey);
        builder.Property(s => s.Provider).HasConversion(
            value => value.ToString(),
            value => value == nameof(StorageProviderKey.Google) ? StorageProviderKey.Google : StorageProviderKey.Unavailable)
            .HasMaxLength(16);
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.AccountEmail).HasMaxLength(320);
        builder.Property(s => s.AccountSubject).HasMaxLength(200);
        builder.Property(s => s.KeyId).HasMaxLength(32);
        builder.Property(s => s.Scopes).HasMaxLength(1000);
        builder.Property(s => s.FolderId).HasMaxLength(512);
        builder.Property(s => s.FolderName).HasMaxLength(200);
        builder.Property(s => s.FolderWebUrl).HasMaxLength(1000);
        builder.Property(s => s.PreviousFolderId).HasMaxLength(512);
        builder.Property(s => s.PreviousFolderName).HasMaxLength(200);
        builder.Property(s => s.PreviousFolderWebUrl).HasMaxLength(1000);
        builder.Property(s => s.LastError).HasMaxLength(32);

        builder.HasIndex(s => s.RevokeAfter).HasFilter("\"EncryptedRefreshToken\" IS NOT NULL");
        builder.HasIndex(s => new { s.Provider, s.AccountSubject });
    }
}

internal sealed class PendingConnectionConfiguration : IEntityTypeConfiguration<PendingConnection>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<PendingConnection> builder)
    {
        builder.ToTable("PendingConnections");
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Ignore(c => c.CredentialsKey);
        builder.Property(c => c.Provider).HasConversion(
            value => value.ToString(),
            value => value == nameof(StorageProviderKey.Google) ? StorageProviderKey.Google : StorageProviderKey.Unavailable)
            .HasMaxLength(16);
        builder.Property(c => c.AccountEmail).HasMaxLength(320);
        builder.Property(c => c.AccountSubject).HasMaxLength(200);
        builder.Property(c => c.KeyId).HasMaxLength(32);
        builder.Property(c => c.Scopes).HasMaxLength(1000);
        builder.Property(c => c.FolderId).HasMaxLength(512);
        builder.Property(c => c.FolderName).HasMaxLength(200);
        builder.Property(c => c.FolderWebUrl).HasMaxLength(1000);
        builder.Property(c => c.LastTest)
            .HasColumnType("jsonb")
            .HasConversion(
                v => v == null ? null : JsonSerializer.Serialize(v, Json),
                v => v == null ? null : JsonSerializer.Deserialize<ConnectionTestResult>(v, Json),
                new ValueComparer<ConnectionTestResult?>(
                    (a, b) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json),
                    v => JsonSerializer.Serialize(v, Json).GetHashCode(),
                    v => v));

        builder.HasIndex(c => c.OwnerUserId);
        builder.HasIndex(c => c.ExpiresAt);
        builder.HasIndex(c => new { c.Provider, c.AccountSubject });
    }
}

internal sealed class UploadConfiguration : IEntityTypeConfiguration<Upload>
{
    public void Configure(EntityTypeBuilder<Upload> builder)
    {
        builder.ToTable("Uploads", t => t.HasCheckConstraint("CK_Uploads_DeclaredBytes", "\"DeclaredBytes\" > 0"));
        builder.Property(u => u.Id).ValueGeneratedNever();
        builder.Property(u => u.GuestName).HasMaxLength(Upload.GuestNameMaxLength);
        builder.Property(u => u.OriginalName).HasMaxLength(Upload.OriginalNameMaxLength);
        builder.Property(u => u.MimeType).HasMaxLength(100);
        builder.Property(u => u.Mode).HasConversion<string>().HasMaxLength(16);
        builder.Property(u => u.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(u => u.FolderId).HasMaxLength(512);
        builder.Property(u => u.DriveFileId).HasMaxLength(512);
        builder.Property(u => u.WebViewLink).HasMaxLength(1000);
        builder.Property(u => u.RejectReason).HasMaxLength(32);
        builder.Ignore(u => u.IsVideo);

        builder.HasOne<PhotoEvent>().WithMany().HasForeignKey(u => u.EventId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(u => new { u.EventId, u.FolderId, u.Status, u.CreatedAt });
        builder.HasIndex(u => new { u.EventId, u.DeviceId });
        builder.HasIndex(u => u.CreatedAt).HasFilter("\"Status\" = 'Pending'");
    }
}
