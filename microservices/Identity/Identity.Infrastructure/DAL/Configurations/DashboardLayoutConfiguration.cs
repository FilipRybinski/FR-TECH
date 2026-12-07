using System.Text.Json;
using Identity.Core.Dashboard;
using Identity.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.DAL.Configurations;

internal sealed class DashboardLayoutConfiguration : IEntityTypeConfiguration<DashboardLayout>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<DashboardLayout> builder)
    {
        builder.ToTable("DashboardLayouts");

        // 1–1 with the account like UserPreferences: deleting the account deletes the layout.
        builder.HasKey(l => l.UserId);
        builder.Property(l => l.UserId).ValueGeneratedNever();
        builder.HasQueryFilter(l => l.User.DeletedAt == null);
        builder.HasOne(l => l.User)
            .WithOne()
            .HasForeignKey<DashboardLayout>(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // A save from a device that read an older version must not overwrite a newer one.
        builder.Property(l => l.Version).IsConcurrencyToken();

        // Tiles are read and written whole, never queried: one jsonb column per layout.
        builder.Property(l => l.Desktop)
            .HasColumnType("jsonb")
            .HasConversion(
                tiles => JsonSerializer.Serialize(tiles, Json),
                json => JsonSerializer.Deserialize<List<DashboardTile>>(json, Json) ?? new List<DashboardTile>(),
                TilesComparer());

        builder.Property(l => l.Mobile)
            .HasColumnType("jsonb")
            .HasConversion(
                tiles => tiles == null ? null : JsonSerializer.Serialize(tiles, Json),
                json => json == null ? null : JsonSerializer.Deserialize<List<DashboardTile>>(json, Json),
                NullableTilesComparer());
    }

    private static ValueComparer<List<DashboardTile>> TilesComparer() => new(
        (a, b) => a != null && b != null && a.SequenceEqual(b),
        tiles => tiles.Aggregate(0, (hash, tile) => HashCode.Combine(hash, tile.GetHashCode())),
        tiles => tiles.ToList());

    private static ValueComparer<List<DashboardTile>?> NullableTilesComparer() => new(
        (a, b) => a == null ? b == null : b != null && a.SequenceEqual(b),
        tiles => tiles == null ? 0 : tiles.Aggregate(0, (hash, tile) => HashCode.Combine(hash, tile.GetHashCode())),
        tiles => tiles == null ? null : tiles.ToList());
}
