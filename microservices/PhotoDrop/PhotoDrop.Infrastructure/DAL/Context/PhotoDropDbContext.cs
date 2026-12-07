using MassTransit;
using Microsoft.EntityFrameworkCore;
using PhotoDrop.Core.Entities;

namespace PhotoDrop.Infrastructure.DAL.Context;

internal sealed class PhotoDropDbContext(DbContextOptions<PhotoDropDbContext> options) : DbContext(options)
{
    public DbSet<PhotoEvent> Events => Set<PhotoEvent>();
    public DbSet<EventStorage> Storages => Set<EventStorage>();
    public DbSet<PendingConnection> PendingConnections => Set<PendingConnection>();
    public DbSet<Upload> Uploads => Set<Upload>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);

        // MassTransit transactional outbox (owner notifications) and inbox (UserDeleted, access changes).
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
    }
}
