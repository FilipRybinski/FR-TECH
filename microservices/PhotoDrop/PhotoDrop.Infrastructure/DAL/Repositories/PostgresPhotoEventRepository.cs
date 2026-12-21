using Microsoft.EntityFrameworkCore;
using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Repositories;
using PhotoDrop.Infrastructure.DAL.Context;

namespace PhotoDrop.Infrastructure.DAL.Repositories;

internal sealed class PostgresPhotoEventRepository(PhotoDropDbContext db) : IPhotoEventRepository
{
    private const int TopGuests = 5;
    private const int SummaryEvents = 3;

    /// <summary>Finished files of the folder the event uses now. Files of a previous folder are not counted or listed.</summary>
    private IQueryable<Upload> Done => db.Uploads.Where(u => u.Status == UploadStatus.Done
                                                            && db.Storages.Any(s => s.EventId == u.EventId && s.FolderId == u.FolderId));

    private IQueryable<Upload> DoneAnyFolder => db.Uploads.Where(u => u.Status == UploadStatus.Done);

    public Task<PhotoEvent?> GetOwnedAsync(Guid ownerUserId, Guid eventId, CancellationToken cancellationToken) =>
        db.Events.SingleOrDefaultAsync(e => e.Id == eventId && e.OwnerUserId == ownerUserId, cancellationToken);

    public Task<PhotoEvent?> GetByCodeAsync(string code, CancellationToken cancellationToken) =>
        db.Events.SingleOrDefaultAsync(e => e.Code == code, cancellationToken);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Events.AnyAsync(e => e.Code == code, cancellationToken);

    public void Add(PhotoEvent photoEvent) => db.Events.Add(photoEvent);

    public void Remove(PhotoEvent photoEvent) => db.Events.Remove(photoEvent);

    public async Task<IReadOnlyList<EventListRow>> ListAsync(Guid ownerUserId, IReadOnlyCollection<EventStatus> statuses, string? query,
        EventCursor? after,
        int limit, CancellationToken cancellationToken)
    {
        var events = Owned(ownerUserId, query).AsNoTracking().Where(e => statuses.Contains(e.Status));
        if (after is not null)
        {
            events = events.Where(e => EF.Functions.LessThan(ValueTuple.Create(e.CreatedAt, e.Id),
                ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        var page = await events.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id).Take(limit)
            .ToListAsync(cancellationToken);
        var ids = page.Select(e => e.Id).ToList();
        var counts = await Done.Where(u => ids.Contains(u.EventId))
            .GroupBy(u => u.EventId)
            .Select(g => new { EventId = g.Key, Photos = g.Count(), Guests = g.Select(u => u.DeviceId).Distinct().Count() })
            .ToDictionaryAsync(c => c.EventId, cancellationToken);
        return page.Select(e => counts.TryGetValue(e.Id, out var c) ? new EventListRow(e, c.Photos, c.Guests) : new EventListRow(e, 0, 0))
            .ToList();
    }

    public async Task<EventCountsDto> CountAsync(Guid ownerUserId, string? query, CancellationToken cancellationToken)
    {
        var counts = await Owned(ownerUserId, query).GroupBy(e => e.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count, cancellationToken);
        return new EventCountsDto(counts.GetValueOrDefault(EventStatus.Active), counts.GetValueOrDefault(EventStatus.Closed),
            counts.GetValueOrDefault(EventStatus.Archived));
    }

    public async Task<EventStatsDto> GetStatsAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var stats = await Done.Where(u => u.EventId == eventId)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Photos = g.Count(),
                Guests = g.Select(u => u.DeviceId).Distinct().Count(),
                Bytes = g.Sum(u => u.DeclaredBytes),
                Last = g.Max(u => u.CompletedAt),
            })
            .SingleOrDefaultAsync(cancellationToken);
        return stats is null ? new EventStatsDto(0, 0, 0, null) : new EventStatsDto(stats.Photos, stats.Guests, stats.Bytes, stats.Last);
    }

    public async Task<EventFullStatsDto> GetFullStatsAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var uploads = Done.Where(u => u.EventId == eventId);
        var stats = await uploads
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Videos = g.Count(u => u.MimeType.StartsWith("video/")),
                All = g.Count(),
                Guests = g.Select(u => u.DeviceId).Distinct().Count(),
                Bytes = g.Sum(u => u.DeclaredBytes),
                Last = g.Max(u => u.CompletedAt),
            })
            .SingleOrDefaultAsync(cancellationToken);
        var top = await uploads.GroupBy(u => u.GuestName)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .Take(TopGuests)
            .ToListAsync(cancellationToken);
        return stats is null
            ? new EventFullStatsDto(0, 0, 0, 0, null, [])
            : new EventFullStatsDto(stats.All - stats.Videos, stats.Videos, stats.Guests, stats.Bytes, stats.Last,
                top.Select(t => new TopGuestDto(t.Name, t.Count)).ToList());
    }

    public async Task<PhotoDropSummaryDto> GetSummaryAsync(Guid ownerUserId, DateTime todayStart, CancellationToken cancellationToken)
    {
        var owned = db.Events.AsNoTracking().Where(e => e.OwnerUserId == ownerUserId);
        var ownedUploads = Done.Join(owned, u => u.EventId, e => e.Id, (u, _) => u);
        var active = await owned.CountAsync(e => e.Status == EventStatus.Active, cancellationToken);
        var total = await ownedUploads.CountAsync(cancellationToken);
        var today = await ownedUploads.CountAsync(u => u.CompletedAt >= todayStart, cancellationToken);
        var recent = await owned.Where(e => e.Status != EventStatus.Archived)
            .OrderBy(e => e.Status == EventStatus.Active ? 0 : 1)
            .ThenByDescending(e => e.CreatedAt)
            .Take(SummaryEvents)
            .Select(e => new
            {
                e.Id, e.Name, e.ClosesAt, e.Status,
                Photos = db.Uploads.Count(u => u.EventId == e.Id && u.Status == UploadStatus.Done
                                               && db.Storages.Any(s => s.EventId == e.Id && s.FolderId == u.FolderId)),
            })
            .ToListAsync(cancellationToken);
        return new PhotoDropSummaryDto(active, total, today,
            recent.Select(e => new SummaryEventDto(e.Id, e.Name, e.Photos, e.ClosesAt, e.Status.ToValue())).ToList());
    }

    public async Task<bool> AccountStillUsedAsync(Guid ownerUserId, StorageProviderKey provider, string accountSubject,
        Guid? exceptEventId, Guid? exceptConnectionId, CancellationToken cancellationToken)
    {
        var inEvents = await db.Storages.AnyAsync(s => s.Provider == provider && s.AccountSubject == accountSubject
                                                         && s.EncryptedRefreshToken != null
                                                         && (exceptEventId == null || s.EventId != exceptEventId)
                                                         && db.Events.Any(e => e.Id == s.EventId && e.OwnerUserId == ownerUserId),
            cancellationToken);
        return inEvents || await db.PendingConnections.AnyAsync(c => c.OwnerUserId == ownerUserId && c.Provider == provider
                                                                     && c.AccountSubject == accountSubject
                                                                     && (exceptConnectionId == null || c.Id != exceptConnectionId),
            cancellationToken);
    }

    public async Task<IReadOnlyList<PhotoEvent>> ListDueForAutoCloseAsync(DateTime now, int limit, CancellationToken cancellationToken) =>
        await db.Events.Where(e => e.Status == EventStatus.Active && e.ClosesAt != null && e.ClosesAt <= now)
            .OrderBy(e => e.ClosesAt).Take(limit).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PhotoEvent>> ListEndRemindersDueAsync(DateTime now, int limit, CancellationToken cancellationToken)
    {
        // Filtered in the database (partial index on ClosesAt); the entity re-checks IsEndReminderDue before sending.
        var horizon = now + PhotoEvent.EndReminderLead;
        return await db.Events.Where(e => e.EndReminderEnabled && e.EndReminderSentAt == null && e.Status == EventStatus.Active
                                          && e.OwnerSuspendedAt == null && e.ClosesAt != null && e.ClosesAt > now && e.ClosesAt <= horizon)
            .OrderBy(e => e.ClosesAt).Take(limit).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PhotoEvent>> ListTokensToForgetAsync(DateTime now, int limit, CancellationToken cancellationToken) =>
        await db.Events.Where(e => e.Storage != null && e.Storage.EncryptedRefreshToken != null && e.Storage.RevokeAfter != null
                                   && e.Storage.RevokeAfter <= now)
            .OrderBy(e => e.Storage!.RevokeAfter).ThenBy(e => e.Id).Take(limit).ToListAsync(cancellationToken);

    /// <summary>
    /// Only events that have something to say right now: the "last summary more than an hour ago" condition is part of the
    /// query, before the order and the limit, so recently notified events cannot fill the batch and starve the rest.
    /// </summary>
    public async Task<IReadOnlyList<PhotoEvent>> ListToNotifyAsync(DateTime summarySentBefore, int limit, CancellationToken cancellationToken) =>
        await db.Events.Where(e => (e.UnnotifiedUploads > 0
                                    && (!e.NotifyOwner || e.LastNotifiedAt == null || e.LastNotifiedAt <= summarySentBefore))
                                   || (e.Storage != null && e.Storage.Status == StorageStatus.Error && e.Storage.ErrorNotifiedAt == null)
                                   || (e.Storage != null && e.Storage.LowSpace && e.Storage.LowSpaceNotifiedAt == null
                                       && e.Storage.Status == StorageStatus.Active))
            .OrderBy(e => e.Id).Take(limit).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PhotoEvent>> ListActiveWithStorageAsync(Guid? afterId, int limit, CancellationToken cancellationToken) =>
        await db.Events.Where(e => e.Status == EventStatus.Active && e.Storage != null && e.Storage.EncryptedRefreshToken != null
                                   && (afterId == null || e.Id.CompareTo(afterId.Value) > 0))
            .OrderBy(e => e.Id).Take(limit).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PhotoEvent>> ListByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken) =>
        await db.Events.Where(e => e.OwnerUserId == ownerUserId).ToListAsync(cancellationToken);

    public void AddUpload(Upload upload) => db.Uploads.Add(upload);

    public Task<Upload?> GetUploadAsync(Guid eventId, Guid uploadId, CancellationToken cancellationToken) =>
        db.Uploads.SingleOrDefaultAsync(u => u.Id == uploadId && u.EventId == eventId, cancellationToken);

    public async Task<IReadOnlyList<Upload>> GetUploadsAsync(Guid eventId, IReadOnlyCollection<Guid> uploadIds,
        CancellationToken cancellationToken) =>
        await db.Uploads.Where(u => u.EventId == eventId && uploadIds.Contains(u.Id)).ToListAsync(cancellationToken);

    public Task<int> CountDeviceUploadsAsync(Guid eventId, Guid deviceId, CancellationToken cancellationToken) =>
        db.Uploads.CountAsync(u => u.EventId == eventId && u.DeviceId == deviceId
                                   && (u.Status == UploadStatus.Pending || u.Status == UploadStatus.Done), cancellationToken);

    public Task<int> CountFolderUploadsAsync(Guid eventId, string folderId, CancellationToken cancellationToken) =>
        DoneAnyFolder.CountAsync(u => u.EventId == eventId && u.FolderId == folderId, cancellationToken);

    public Task<int> CountDoneDeviceUploadsAsync(Guid eventId, Guid deviceId, CancellationToken cancellationToken) =>
        DoneAnyFolder.CountAsync(u => u.EventId == eventId && u.DeviceId == deviceId, cancellationToken);

    public async Task<IReadOnlyList<Upload>> ListUploadsAsync(Guid eventId, UploadCursor? after, int limit,
        CancellationToken cancellationToken)
    {
        var uploads = Done.AsNoTracking().Where(u => u.EventId == eventId);
        if (after is not null)
        {
            uploads = uploads.Where(u => EF.Functions.LessThan(ValueTuple.Create(u.CreatedAt, u.Id),
                ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        return await uploads.OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id).Take(limit).ToListAsync(cancellationToken);
    }

    public Task<int> ExpirePendingUploadsAsync(DateTime olderThan, DateTime now, CancellationToken cancellationToken) =>
        db.Uploads.Where(u => u.Status == UploadStatus.Pending && u.CreatedAt < olderThan)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UploadStatus.Expired).SetProperty(u => u.CompletedAt, now),
                cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    private IQueryable<PhotoEvent> Owned(Guid ownerUserId, string? query)
    {
        var events = db.Events.Where(e => e.OwnerUserId == ownerUserId);
        return query is null ? events : events.Where(e => EF.Functions.ILike(e.Name, "%" + EscapeLike(query) + "%", "\\"));
    }

    private static string EscapeLike(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}

internal sealed class PostgresPendingConnectionRepository(PhotoDropDbContext db) : IPendingConnectionRepository
{
    public Task<PendingConnection?> GetOwnedAsync(Guid ownerUserId, Guid id, CancellationToken cancellationToken) =>
        db.PendingConnections.SingleOrDefaultAsync(c => c.Id == id && c.OwnerUserId == ownerUserId, cancellationToken);

    public void Add(PendingConnection connection) => db.PendingConnections.Add(connection);

    public void Remove(PendingConnection connection) => db.PendingConnections.Remove(connection);

    public async Task<IReadOnlyList<PendingConnection>> ListExpiredAsync(DateTime now, int limit, CancellationToken cancellationToken) =>
        await db.PendingConnections.Where(c => c.ExpiresAt <= now).OrderBy(c => c.ExpiresAt).Take(limit).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PendingConnection>> ListByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken) =>
        await db.PendingConnections.Where(c => c.OwnerUserId == ownerUserId).ToListAsync(cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
