using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;

namespace PhotoDrop.Core.Repositories;

/// <summary>A row of the event list with its counters.</summary>
public sealed record EventListRow(PhotoEvent Event, int Photos, int Guests);

/// <summary>Position in the event list (newest first).</summary>
public sealed record EventCursor(DateTime CreatedAt, Guid Id);

public sealed record UploadCursor(DateTime CreatedAt, Guid Id);

/// <summary>Events, their connections and uploads. Reads of one owner are always filtered by the owner id.</summary>
public interface IPhotoEventRepository
{
    /// <summary>Tracked event with its storage; null when it does not exist or belongs to someone else.</summary>
    Task<PhotoEvent?> GetOwnedAsync(Guid ownerUserId, Guid eventId, CancellationToken cancellationToken);

    /// <summary>Tracked event with its storage by guest code.</summary>
    Task<PhotoEvent?> GetByCodeAsync(string code, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    void Add(PhotoEvent photoEvent);

    /// <summary>Deletes the event, its storage and uploads for good (no soft delete, § 4.2).</summary>
    void Remove(PhotoEvent photoEvent);

    Task<IReadOnlyList<EventListRow>> ListAsync(Guid ownerUserId, IReadOnlyCollection<EventStatus> statuses, string? query,
        EventCursor? after,
        int limit, CancellationToken cancellationToken);

    Task<EventCountsDto> CountAsync(Guid ownerUserId, string? query, CancellationToken cancellationToken);

    Task<EventStatsDto> GetStatsAsync(Guid eventId, CancellationToken cancellationToken);

    Task<EventFullStatsDto> GetFullStatsAsync(Guid eventId, CancellationToken cancellationToken);

    Task<PhotoDropSummaryDto> GetSummaryAsync(Guid ownerUserId, DateTime todayStart, CancellationToken cancellationToken);

    /// <summary>Whether another token of the owner (active or not yet forgotten event, or a wizard connection) comes from the
    /// same cloud account: then a grant-wide revoke would break it (§ 4.3a).</summary>
    Task<bool> AccountStillUsedAsync(Guid ownerUserId, StorageProviderKey provider, string accountSubject, Guid? exceptEventId,
        Guid? exceptConnectionId, CancellationToken cancellationToken);

    // ---- background jobs (tracked)
    Task<IReadOnlyList<PhotoEvent>> ListDueForAutoCloseAsync(DateTime now, int limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<PhotoEvent>> ListEndRemindersDueAsync(DateTime now, int limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<PhotoEvent>> ListTokensToForgetAsync(DateTime now, int limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<PhotoEvent>> ListToNotifyAsync(DateTime summarySentBefore, int limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<PhotoEvent>> ListActiveWithStorageAsync(Guid? afterId, int limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<PhotoEvent>> ListByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken);

    // ---- uploads
    void AddUpload(Upload upload);
    Task<Upload?> GetUploadAsync(Guid eventId, Guid uploadId, CancellationToken cancellationToken);

    /// <summary>Tracked uploads of this event with the given ids (ids of other events or unknown ones are simply missing).</summary>
    Task<IReadOnlyList<Upload>> GetUploadsAsync(Guid eventId, IReadOnlyCollection<Guid> uploadIds, CancellationToken cancellationToken);

    /// <summary>Uploads of a device that count toward its limit (pending and done).</summary>
    Task<int> CountDeviceUploadsAsync(Guid eventId, Guid deviceId, CancellationToken cancellationToken);
    /// <summary>Finished files that went to the given cloud folder of the event (the "previous folder" counter).</summary>
    Task<int> CountFolderUploadsAsync(Guid eventId, string folderId, CancellationToken cancellationToken);
    Task<int> CountDoneDeviceUploadsAsync(Guid eventId, Guid deviceId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Upload>> ListUploadsAsync(Guid eventId, UploadCursor? after, int limit, CancellationToken cancellationToken);

    /// <summary>Pending uploads started before <paramref name="olderThan"/> become expired; returns how many.</summary>
    Task<int> ExpirePendingUploadsAsync(DateTime olderThan, DateTime now, CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public interface IPendingConnectionRepository
{
    Task<PendingConnection?> GetOwnedAsync(Guid ownerUserId, Guid id, CancellationToken cancellationToken);
    void Add(PendingConnection connection);
    void Remove(PendingConnection connection);
    Task<IReadOnlyList<PendingConnection>> ListExpiredAsync(DateTime now, int limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<PendingConnection>> ListByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
