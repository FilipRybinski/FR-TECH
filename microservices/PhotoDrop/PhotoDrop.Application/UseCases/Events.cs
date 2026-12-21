using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Application.Mapping;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.Services;
using PhotoDrop.Core.Codes;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Exceptions;
using PhotoDrop.Core.Repositories;
using PhotoDrop.Core.Storage;
using Shared.Core.Abstractions;

namespace PhotoDrop.Application.UseCases;

/// <summary>Things every event use case needs: loading the owner's event, its DTO, codes, the summary cache.</summary>
public sealed class EventServices(
    IPhotoEventRepository events,
    IPhotoDropCache cache,
    IOptions<PhotoDropConfiguration> options,
    TimeProvider timeProvider)
{
    public IPhotoEventRepository Events => events;
    public DateTime Now => timeProvider.GetUtcNow().UtcDateTime;
    public string PublicBaseUrl => options.Value.PublicBaseUrl;

    public async Task<PhotoEvent> GetAsync(Guid userId, Guid eventId, CancellationToken cancellationToken) =>
        await events.GetOwnedAsync(userId, eventId, cancellationToken) ?? throw new EventNotFoundException();

    public async Task<PhotoEventDto> ToDtoAsync(PhotoEvent photoEvent, CancellationToken cancellationToken)
    {
        var stats = await events.GetStatsAsync(photoEvent.Id, cancellationToken);
        var previous = photoEvent.Storage?.PreviousFolderId is { } folderId
            ? await events.CountFolderUploadsAsync(photoEvent.Id, folderId, cancellationToken)
            : 0;
        return photoEvent.ToDto(stats, PublicBaseUrl, previous);
    }

    /// <summary>Saves and drops the cached dashboard summary of the owner.</summary>
    public async Task SaveAsync(Guid ownerUserId, CancellationToken cancellationToken)
    {
        await events.SaveChangesAsync(cancellationToken);
        await cache.RemoveAsync(CacheKeys.Summary(ownerUserId), cancellationToken);
    }

    /// <summary>A code no event uses (collisions are practically impossible at 2^50, but cheap to rule out).</summary>
    public async Task<string> NewCodeAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var code = CodeGenerator.NewCode();
            if (!await events.CodeExistsAsync(code, cancellationToken))
            {
                return code;
            }
        }

        throw new InvalidOperationException("Could not generate a unique event code.");
    }

    public static EventRules ToRules(EventRulesRequest rules) => new(
        rules.ClosesAt?.ToUniversalTime(),
        EnumValues.ParseGuestNameMode(rules.GuestNameMode),
        rules.PerDeviceLimit,
        rules.AllowVideos,
        string.IsNullOrEmpty(rules.Pin) ? null : PinProtection.Hash(rules.Pin),
        rules.NotifyOwner);

    /// <summary>A tested wizard connection of the owner with a folder; anything else is 409 <c>CONNECTION_NOT_TESTED</c>.</summary>
    public static PendingConnection RequireTested(PendingConnection connection) =>
        connection is { LastTestOk: true, FolderId: not null } ? connection : throw new ConnectionNotTestedException();
}

// ---- list, create, read, update

public sealed record ListEvents(Guid UserId, string? Status, string? Query, string? Cursor, int? Limit) : IQuery<PhotoEventPageDto>;

public sealed class ListEventsHandler(EventServices services) : IQueryHandler<ListEvents, PhotoEventPageDto>
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;

    public async Task<PhotoEventPageDto> HandleAsync(ListEvents query, CancellationToken cancellationToken)
    {
        var statuses = EventListFilter.Statuses(query.Status);
        var limit = Math.Clamp(query.Limit ?? DefaultLimit, 1, MaxLimit);
        var after = EventCursors.Decode(query.Cursor);
        var search = string.IsNullOrWhiteSpace(query.Query) ? null : query.Query.Trim();

        var rows = await services.Events.ListAsync(query.UserId, statuses, search, after, limit + 1, cancellationToken);
        var counts = await services.Events.CountAsync(query.UserId, search, cancellationToken);
        var page = rows.Take(limit).ToList();
        var next = rows.Count > limit ? EventCursors.Encode(page[^1].Event.CreatedAt, page[^1].Event.Id) : null;
        return new PhotoEventPageDto(page.Select(r => r.ToListItem(services.PublicBaseUrl)).ToList(), next, counts);
    }
}

/// <summary>
/// The <c>status</c> filter of the list: <c>all</c> (default), <c>active</c>, <c>ended</c> (closed and archived). The older
/// <c>closed</c> and <c>archived</c> are still accepted. The cursor does not depend on the filter.
/// </summary>
public static class EventListFilter
{
    public static bool IsValid(string? status) => status is null or "all" or "active" or "ended" or "closed" or "archived";

    public static IReadOnlyList<EventStatus> Statuses(string? status) => status switch
    {
        "active" => [EventStatus.Active],
        "ended" => [EventStatus.Closed, EventStatus.Archived],
        "closed" => [EventStatus.Closed],
        "archived" => [EventStatus.Archived],
        _ => [EventStatus.Active, EventStatus.Closed, EventStatus.Archived],
    };
}

/// <summary>Opaque cursors (base64 of time and id).</summary>
public static class EventCursors
{
    public static string Encode(DateTime createdAt, Guid id) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{createdAt.Ticks}:{id}"));

    public static EventCursor? Decode(string? cursor) => Parse(cursor) is { } p ? new EventCursor(p.CreatedAt, p.Id) : null;

    public static UploadCursor? DecodeUpload(string? cursor) => Parse(cursor) is { } p ? new UploadCursor(p.CreatedAt, p.Id) : null;

    public static bool IsValid(string? cursor) => cursor is null || Parse(cursor) is not null;

    private static (DateTime CreatedAt, Guid Id)? Parse(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return null;
        }

        try
        {
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split(':');
            return parts.Length == 2 && long.TryParse(parts[0], out var ticks) && Guid.TryParse(parts[1], out var id)
                ? (new DateTime(ticks, DateTimeKind.Utc), id)
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

public sealed record CreateEvent(Guid UserId, CreatePhotoEventRequest Request) : IQuery<PhotoEventDto>;

public sealed class CreateEventHandler(EventServices services, PendingConnections pending, IPendingConnectionRepository connections)
    : IQueryHandler<CreateEvent, PhotoEventDto>
{
    public async Task<PhotoEventDto> HandleAsync(CreateEvent command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        var connection = EventServices.RequireTested(await pending.GetAsync(command.UserId, request.PendingConnectionId, cancellationToken));
        var now = services.Now;
        if (request.Rules.ClosesAt is { } closesAt && closesAt.ToUniversalTime() <= now)
        {
            throw new ClosesAtInPastException();
        }

        var photoEvent = new PhotoEvent(command.UserId, request.Name, request.EventDate, request.OrganizerLabel, request.Greeting,
            await services.NewCodeAsync(cancellationToken), EventServices.ToRules(request.Rules), now);
        photoEvent.AttachStorage(new EventStorage(photoEvent.Id, connection, now));
        services.Events.Add(photoEvent);

        // The token moves from the wizard connection to the event: the wizard row goes in the same transaction.
        connections.Remove(connection);
        await services.SaveAsync(command.UserId, cancellationToken);
        return await services.ToDtoAsync(photoEvent, cancellationToken);
    }
}

public sealed record GetEvent(Guid UserId, Guid EventId) : IQuery<PhotoEventDto>;

public sealed class GetEventHandler(EventServices services) : IQueryHandler<GetEvent, PhotoEventDto>
{
    public async Task<PhotoEventDto> HandleAsync(GetEvent query, CancellationToken cancellationToken) =>
        await services.ToDtoAsync(await services.GetAsync(query.UserId, query.EventId, cancellationToken), cancellationToken);
}

public sealed record UpdateEvent(Guid UserId, Guid EventId, UpdatePhotoEventRequest Request) : IQuery<PhotoEventDto>;

public sealed class UpdateEventHandler(EventServices services) : IQueryHandler<UpdateEvent, PhotoEventDto>
{
    public async Task<PhotoEventDto> HandleAsync(UpdateEvent command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        var request = command.Request;
        photoEvent.Update(request.Name, request.EventDate, request.OrganizerLabel, request.Greeting,
            EventServices.ToRules(request.Rules), keepPin: request.Rules.KeepPin && string.IsNullOrEmpty(request.Rules.Pin),
            services.Now);
        await services.SaveAsync(command.UserId, cancellationToken);
        return await services.ToDtoAsync(photoEvent, cancellationToken);
    }
}

// ---- life cycle (§ 3.1)

public sealed record CloseEvent(Guid UserId, Guid EventId, bool Archive) : IQuery<PhotoEventDto>;

public sealed class CloseEventHandler(EventServices services) : IQueryHandler<CloseEvent, PhotoEventDto>
{
    public async Task<PhotoEventDto> HandleAsync(CloseEvent command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        // The token stays for the 30-minute grace window; the cleanup job deletes (and revokes) it afterwards.
        photoEvent.Close(command.Archive, services.Now);
        await services.SaveAsync(command.UserId, cancellationToken);
        return await services.ToDtoAsync(photoEvent, cancellationToken);
    }
}

/// <summary>Turns the e-mail reminder before the end on or off (idempotent). Only the owner's own collection; a foreign one is 404.</summary>
public sealed record SetEndReminder(Guid UserId, Guid EventId, bool Enabled) : IQuery<PhotoEventDto>;

public sealed class SetEndReminderHandler(EventServices services) : IQueryHandler<SetEndReminder, PhotoEventDto>
{
    public async Task<PhotoEventDto> HandleAsync(SetEndReminder command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        photoEvent.SetEndReminder(command.Enabled, services.Now);
        await services.SaveAsync(command.UserId, cancellationToken);
        return await services.ToDtoAsync(photoEvent, cancellationToken);
    }
}

public sealed record ReopenEvent(Guid UserId, Guid EventId, Guid PendingConnectionId, DateTime? ClosesAt) : IQuery<PhotoEventDto>;

public sealed class ReopenEventHandler(EventServices services, PendingConnections pending, IPendingConnectionRepository connections,
    TokenRevoker revoker) : IQueryHandler<ReopenEvent, PhotoEventDto>
{
    public async Task<PhotoEventDto> HandleAsync(ReopenEvent command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        var connection = EventServices.RequireTested(await pending.GetAsync(command.UserId, command.PendingConnectionId, cancellationToken));
        var now = services.Now;
        photoEvent.Reopen(command.ClosesAt?.ToUniversalTime(), now);
        await StorageSwap.AttachAsync(photoEvent, connection, revoker, now, cancellationToken);
        connections.Remove(connection);
        await services.SaveAsync(command.UserId, cancellationToken);
        return await services.ToDtoAsync(photoEvent, cancellationToken);
    }
}

/// <summary>"Połącz ponownie / zmień chmurę" of an active event.</summary>
public sealed record ReplaceStorage(Guid UserId, Guid EventId, Guid PendingConnectionId) : IQuery<PhotoEventDto>;

public sealed class ReplaceStorageHandler(EventServices services, PendingConnections pending, IPendingConnectionRepository connections,
    TokenRevoker revoker) : IQueryHandler<ReplaceStorage, PhotoEventDto>
{
    public async Task<PhotoEventDto> HandleAsync(ReplaceStorage command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        if (!photoEvent.IsActive)
        {
            throw new InvalidEventStateException(photoEvent.Status, "re-connect");
        }

        var connection = EventServices.RequireTested(await pending.GetAsync(command.UserId, command.PendingConnectionId, cancellationToken));
        await StorageSwap.AttachAsync(photoEvent, connection, revoker, services.Now, cancellationToken);
        connections.Remove(connection);
        await services.SaveAsync(command.UserId, cancellationToken);
        return await services.ToDtoAsync(photoEvent, cancellationToken);
    }
}

internal static class StorageSwap
{
    /// <summary>The old token (if still kept) is revoked by the rule, then the tested connection takes its place.</summary>
    public static async Task AttachAsync(PhotoEvent photoEvent, PendingConnection connection, TokenRevoker revoker, DateTime now,
        CancellationToken cancellationToken)
    {
        if (photoEvent.Storage is { } storage)
        {
            if (storage.HasToken)
            {
                await revoker.RevokeAsync(photoEvent.OwnerUserId, storage, photoEvent.Id, connection.Id, cancellationToken);
                storage.ForgetToken();
            }

            // A new account cannot read the cover file of the old one.
            if (storage.AccountSubject != connection.AccountSubject)
            {
                photoEvent.SetCover(null, now);
            }

            storage.Connect(connection, now);
        }
        else
        {
            photoEvent.AttachStorage(new EventStorage(photoEvent.Id, connection, now));
        }
    }
}

public sealed record ArchiveEvent(Guid UserId, Guid EventId) : IQuery<PhotoEventDto>;

public sealed class ArchiveEventHandler(EventServices services) : IQueryHandler<ArchiveEvent, PhotoEventDto>
{
    public async Task<PhotoEventDto> HandleAsync(ArchiveEvent command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        photoEvent.Archive(services.Now);
        await services.SaveAsync(command.UserId, cancellationToken);
        return await services.ToDtoAsync(photoEvent, cancellationToken);
    }
}

public sealed record RestoreEvent(Guid UserId, Guid EventId) : IQuery<PhotoEventDto>;

public sealed class RestoreEventHandler(EventServices services) : IQueryHandler<RestoreEvent, PhotoEventDto>
{
    public async Task<PhotoEventDto> HandleAsync(RestoreEvent command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        photoEvent.Restore(services.Now);
        await services.SaveAsync(command.UserId, cancellationToken);
        return await services.ToDtoAsync(photoEvent, cancellationToken);
    }
}

public sealed record RotateCode(Guid UserId, Guid EventId) : IQuery<PhotoEventDto>;

public sealed class RotateCodeHandler(EventServices services) : IQueryHandler<RotateCode, PhotoEventDto>
{
    public async Task<PhotoEventDto> HandleAsync(RotateCode command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        photoEvent.RotateCode(await services.NewCodeAsync(cancellationToken), services.Now);
        await services.SaveAsync(command.UserId, cancellationToken);
        return await services.ToDtoAsync(photoEvent, cancellationToken);
    }
}

/// <summary>Deletes the event's data in FR-TECH; the folder and the photos stay in the cloud.</summary>
public sealed record DeleteEvent(Guid UserId, Guid EventId) : ICommand;

public sealed class DeleteEventHandler(EventServices services, TokenRevoker revoker) : ICommandHandler<DeleteEvent>
{
    public async Task HandleAsync(DeleteEvent command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.Events.GetOwnedAsync(command.UserId, command.EventId, cancellationToken);
        if (photoEvent is null)
        {
            return;
        }

        if (photoEvent.Storage is { HasToken: true } storage)
        {
            await revoker.RevokeAsync(command.UserId, storage, photoEvent.Id, null, cancellationToken);
        }

        services.Events.Remove(photoEvent);
        await services.SaveAsync(command.UserId, cancellationToken);
    }
}

// ---- cover (§ 4.5): stored in the organizer's cloud, never here

public sealed record SetCover(Guid UserId, Guid EventId, byte[] Content) : IQuery<PhotoEventDto>;

public sealed class SetCoverHandler(EventServices services, StorageAccess access) : IQueryHandler<SetCover, PhotoEventDto>
{
    public const int MaxBytes = 5 * 1024 * 1024;

    public async Task<PhotoEventDto> HandleAsync(SetCover command, CancellationToken cancellationToken)
    {
        var mimeType = FileSignatures.CoverType(command.Content);
        if (command.Content.Length is 0 or > MaxBytes || mimeType is null)
        {
            throw new InvalidCoverException();
        }

        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        var storage = ActiveStorage(photoEvent);
        var provider = access.Provider(storage.Provider);
        var token = await StorageCalls.RunAsync(() => access.AccessTokenAsync(storage, cancellationToken));
        var name = mimeType == "image/png" ? "_okladka.png" : "_okladka.jpg";
        var fileId = await StorageCalls.RunAsync(() =>
            provider.WriteFileAsync(token, storage.FolderId, name, mimeType, command.Content, cancellationToken));
        var previous = photoEvent.CoverFileId;
        photoEvent.SetCover(fileId, services.Now);
        await services.SaveAsync(command.UserId, cancellationToken);
        if (previous is not null && previous != fileId)
        {
            try
            {
                await provider.DeleteAsync(token, previous, cancellationToken);
            }
            catch (StorageException)
            {
                // The old cover may stay in the folder; it is no longer referenced.
            }
        }

        return await services.ToDtoAsync(photoEvent, cancellationToken);
    }

    public static EventStorage ActiveStorage(PhotoEvent photoEvent) =>
        photoEvent is { IsActive: true, Storage: { HasToken: true, Status: not StorageStatus.Ended } storage }
            ? storage
            : throw new InvalidEventStateException(photoEvent.Status, "change files of");
}

public sealed record DeleteCover(Guid UserId, Guid EventId) : IQuery<PhotoEventDto>;

public sealed class DeleteCoverHandler(EventServices services, StorageAccess access, ILogger<DeleteCoverHandler> logger)
    : IQueryHandler<DeleteCover, PhotoEventDto>
{
    public async Task<PhotoEventDto> HandleAsync(DeleteCover command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        // Refuse before touching the cloud file: an archived collection must stay unchanged.
        photoEvent.EnsureNotArchived();
        if (photoEvent.CoverFileId is { } fileId && photoEvent.Storage is { HasToken: true } storage)
        {
            try
            {
                var token = await access.AccessTokenAsync(storage, cancellationToken);
                await access.Provider(storage.Provider).DeleteAsync(token, fileId, cancellationToken);
            }
            catch (StorageException exception)
            {
                logger.LogWarning("Deleting the cover of event {EventId} failed ({Kind})", photoEvent.Id, exception.Kind);
            }
        }

        photoEvent.SetCover(null, services.Now);
        await services.SaveAsync(command.UserId, cancellationToken);
        return await services.ToDtoAsync(photoEvent, cancellationToken);
    }
}

// ---- uploads, thumbnails, stats (§ 4.5, § 5.1)

public sealed record ListUploads(Guid UserId, Guid EventId, string? Cursor, int? Limit) : IQuery<UploadPageDto>;

public sealed class ListUploadsHandler(EventServices services) : IQueryHandler<ListUploads, UploadPageDto>
{
    public const int DefaultLimit = 24;
    public const int MaxLimit = 100;

    public async Task<UploadPageDto> HandleAsync(ListUploads query, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(query.UserId, query.EventId, cancellationToken);
        var limit = Math.Clamp(query.Limit ?? DefaultLimit, 1, MaxLimit);
        var rows = await services.Events.ListUploadsAsync(photoEvent.Id, EventCursors.DecodeUpload(query.Cursor), limit + 1,
            cancellationToken);
        var page = rows.Take(limit).ToList();
        var next = rows.Count > limit ? EventCursors.Encode(page[^1].CreatedAt, page[^1].Id) : null;
        return new UploadPageDto(page.Select(u => u.ToDto()).ToList(), next);
    }
}

public sealed record GetThumbnail(Guid UserId, Guid EventId, Guid UploadId) : IQuery<StorageContent?>;

public sealed class GetThumbnailHandler(EventServices services, StorageAccess access) : IQueryHandler<GetThumbnail, StorageContent?>
{
    public Task<StorageContent?> HandleAsync(GetThumbnail query, CancellationToken cancellationToken) =>
        UploadPictures.OpenAsync(services, access, query.UserId, query.EventId, query.UploadId,
            (provider, token, fileId) => provider.GetThumbnailAsync(token, fileId, cancellationToken), cancellationToken);
}

/// <summary>Larger picture for the viewer (about 1600 px, never the original): the same checks as the thumbnail.</summary>
public sealed record GetPreview(Guid UserId, Guid EventId, Guid UploadId) : IQuery<StorageContent?>;

public sealed class GetPreviewHandler(EventServices services, StorageAccess access) : IQueryHandler<GetPreview, StorageContent?>
{
    public Task<StorageContent?> HandleAsync(GetPreview query, CancellationToken cancellationToken) =>
        UploadPictures.OpenAsync(services, access, query.UserId, query.EventId, query.UploadId,
            (provider, token, fileId) => provider.GetPreviewAsync(token, fileId, cancellationToken), cancellationToken);
}

internal static class UploadPictures
{
    /// <summary>
    /// Owner, upload of this event (404 otherwise), finished, event still active with a token: only then the cloud is asked.
    /// Anything else, and every cloud failure, is "no picture" (null).
    /// </summary>
    public static async Task<StorageContent?> OpenAsync(EventServices services, StorageAccess access, Guid userId, Guid eventId,
        Guid uploadId, Func<IStorageProvider, string, string, Task<StorageContent?>> open, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(userId, eventId, cancellationToken);
        var upload = await services.Events.GetUploadAsync(photoEvent.Id, uploadId, cancellationToken)
                     ?? throw new UploadNotFoundException();
        // A file of a previous folder is no longer reachable with the token of the current one.
        if (upload.FolderId != photoEvent.Storage?.FolderId)
        {
            throw new UploadNotFoundException();
        }

        // Only while active: after closing we no longer have access to the cloud.
        if (upload is not { Status: UploadStatus.Done, DriveFileId: { } fileId } || !photoEvent.IsActive
            || photoEvent.Storage is not { HasToken: true } storage)
        {
            return null;
        }

        try
        {
            var token = await access.AccessTokenAsync(storage, cancellationToken);
            return await open(access.Provider(storage.Provider), token, fileId);
        }
        catch (StorageException)
        {
            return null;
        }
    }
}

/// <summary>"Usunąć zdjęcie z Dysku?": deletes the file in the cloud and marks the upload deleted.</summary>
public sealed record DeleteUpload(Guid UserId, Guid EventId, Guid UploadId) : ICommand;

public sealed class DeleteUploadHandler(EventServices services, StorageAccess access) : ICommandHandler<DeleteUpload>
{
    public async Task HandleAsync(DeleteUpload command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        var upload = await services.Events.GetUploadAsync(photoEvent.Id, command.UploadId, cancellationToken)
                     ?? throw new UploadNotFoundException();
        if (upload.FolderId != photoEvent.Storage?.FolderId)
        {
            throw new UploadNotFoundException();
        }

        if (upload.Status == UploadStatus.Deleted)
        {
            return;
        }

        if (upload.DriveFileId is { } fileId)
        {
            var storage = SetCoverHandler.ActiveStorage(photoEvent);
            var token = await StorageCalls.RunAsync(() => access.AccessTokenAsync(storage, cancellationToken));
            try
            {
                await access.Provider(storage.Provider).DeleteAsync(token, fileId, cancellationToken);
            }
            catch (StorageException exception) when (exception.Kind == StorageErrorKind.NotFound)
            {
                // Already gone in the cloud.
            }
            catch (StorageException exception)
            {
                throw new StorageOperationException(StorageCalls.CodeOf(exception.Kind));
            }
        }

        upload.MarkDeleted(services.Now);
        await services.SaveAsync(command.UserId, cancellationToken);
    }
}

/// <summary>
/// "Usuń zdjęcia": deletes up to 100 photos in the cloud and marks them deleted. The owner and the state of the collection are
/// checked once (404 for a foreign collection, 409 <c>INVALID_EVENT_STATE</c> when it is not active and a file has to go from the
/// cloud), each photo on its own with the logic of <see cref="DeleteUploadHandler"/>: a result per photo, never an all-or-nothing error.
/// </summary>
public sealed record DeleteUploads(Guid UserId, Guid EventId, IReadOnlyList<Guid> Ids) : IQuery<DeleteUploadsResultDto>;

public sealed class DeleteUploadsHandler(EventServices services, StorageAccess access) : IQueryHandler<DeleteUploads, DeleteUploadsResultDto>
{
    public const int MaxIds = 100;
    public const int MaxParallel = 4;
    public const string NotFound = "notFound";
    public const string StorageUnavailable = "storageUnavailable";
    public const string StorageError = "storageError";

    public async Task<DeleteUploadsResultDto> HandleAsync(DeleteUploads command, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(command.UserId, command.EventId, cancellationToken);
        // Ids of other collections look exactly like unknown ones: they are simply not returned for this event.
        var currentFolder = photoEvent.Storage?.FolderId;
        var uploads = (await services.Events.GetUploadsAsync(photoEvent.Id, command.Ids, cancellationToken))
            .Where(u => u.FolderId == currentFolder).ToDictionary(u => u.Id);
        var inCloud = uploads.Values.Where(u => u is { Status: not UploadStatus.Deleted, DriveFileId: not null }).ToList();

        var outcome = new ConcurrentDictionary<Guid, string?>();
        if (inCloud.Count > 0)
        {
            var storage = SetCoverHandler.ActiveStorage(photoEvent);
            var provider = access.Provider(storage.Provider);
            string? token = null;
            try
            {
                token = await access.AccessTokenAsync(storage, cancellationToken);
            }
            catch (StorageException exception)
            {
                // No token: the cloud files stay (marked failed), but photos without a cloud file below are still saved as deleted.
                foreach (var upload in inCloud)
                {
                    outcome[upload.Id] = FailureCode(exception.Kind);
                }
            }

            if (token is not null)
            {
                await Parallel.ForEachAsync(inCloud, new ParallelOptions { MaxDegreeOfParallelism = MaxParallel, CancellationToken = cancellationToken },
                    async (upload, ct) =>
                    {
                        try
                        {
                            await provider.DeleteAsync(token, upload.DriveFileId!, ct);
                            outcome[upload.Id] = null;
                        }
                        catch (StorageException exception) when (exception.Kind == StorageErrorKind.NotFound)
                        {
                            // Already gone in the cloud.
                            outcome[upload.Id] = null;
                        }
                        catch (StorageException exception)
                        {
                            outcome[upload.Id] = FailureCode(exception.Kind);
                        }
                    });
            }
        }

        var now = services.Now;
        foreach (var upload in uploads.Values.Where(u => !outcome.TryGetValue(u.Id, out var code) || code is null))
        {
            upload.MarkDeleted(now);
        }

        await services.SaveAsync(command.UserId, cancellationToken);
        return Result(command.Ids, uploads, outcome);
    }

    /// <summary>Connection-level problems (token, scope, policy) are "unavailable"; everything else the cloud says is an error.</summary>
    internal static string FailureCode(StorageErrorKind kind) => kind switch
    {
        StorageErrorKind.TokenInvalid or StorageErrorKind.ScopeMismatch or StorageErrorKind.AdminPolicy
            or StorageErrorKind.AdminConsentRequired => StorageUnavailable,
        _ => StorageError,
    };

    private static DeleteUploadsResultDto Result(IReadOnlyList<Guid> ids, Dictionary<Guid, Upload> uploads,
        IReadOnlyDictionary<Guid, string?> outcome)
    {
        var deleted = new List<Guid>();
        var failed = new List<UploadDeleteFailureDto>();
        foreach (var id in ids)
        {
            if (!uploads.ContainsKey(id))
            {
                failed.Add(new UploadDeleteFailureDto(id, NotFound));
            }
            else if (outcome.TryGetValue(id, out var code) && code is not null)
            {
                failed.Add(new UploadDeleteFailureDto(id, code));
            }
            else
            {
                deleted.Add(id);
            }
        }

        return new DeleteUploadsResultDto(deleted, failed);
    }
}

public sealed record GetEventStats(Guid UserId, Guid EventId) : IQuery<EventFullStatsDto>;

public sealed class GetEventStatsHandler(EventServices services) : IQueryHandler<GetEventStats, EventFullStatsDto>
{
    public async Task<EventFullStatsDto> HandleAsync(GetEventStats query, CancellationToken cancellationToken)
    {
        var photoEvent = await services.GetAsync(query.UserId, query.EventId, cancellationToken);
        return await services.Events.GetFullStatsAsync(photoEvent.Id, cancellationToken);
    }
}

/// <summary>Data of the dashboard tile (§ 2.3), cached 60 s per owner.</summary>
public sealed record GetSummary(Guid UserId) : IQuery<PhotoDropSummaryDto>;

public sealed class GetSummaryHandler(EventServices services, IPhotoDropCache cache) : IQueryHandler<GetSummary, PhotoDropSummaryDto>
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PhotoDropSummaryDto> HandleAsync(GetSummary query, CancellationToken cancellationToken)
    {
        var key = CacheKeys.Summary(query.UserId);
        if (await cache.GetAsync(key, cancellationToken) is { } cached
            && JsonSerializer.Deserialize<PhotoDropSummaryDto>(cached, Json) is { } hit)
        {
            return hit;
        }

        var summary = await services.Events.GetSummaryAsync(query.UserId, services.Now.Date, cancellationToken);
        await cache.SetAsync(key, JsonSerializer.Serialize(summary, Json), Lifetime, cancellationToken);
        return summary;
    }
}

/// <summary>Recognises files by their first bytes (§ 4.4a), not by what the client declares.</summary>
public static class FileSignatures
{
    public static string? CoverType(ReadOnlySpan<byte> content)
    {
        if (content.Length >= 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF)
        {
            return "image/jpeg";
        }

        return content.Length >= 8 && content[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })
            ? "image/png"
            : null;
    }

    /// <summary>Whether the first bytes of an upload fit the declared type (JPEG, PNG, WebP, HEIC/HEIF, MP4, MOV).</summary>
    public static bool Matches(string mimeType, ReadOnlySpan<byte> head)
    {
        var box = head.Length >= 8 ? Encoding.ASCII.GetString(head[4..8]) : string.Empty;
        var brand = head.Length >= 12 ? Encoding.ASCII.GetString(head[8..12]) : string.Empty;
        var ftyp = box == "ftyp";
        return mimeType switch
        {
            "image/jpeg" or "image/png" => CoverType(head) == mimeType,
            "image/webp" => head.Length >= 12 && Encoding.ASCII.GetString(head[..4]) == "RIFF" && brand == "WEBP",
            "image/heic" or "image/heif" => ftyp && brand is "heic" or "heix" or "hevc" or "heim" or "heis" or "mif1" or "msf1",
            "video/mp4" => ftyp,
            "video/quicktime" => (ftyp && brand == "qt  ") || box is "moov" or "mdat" or "wide",
            _ => false,
        };
    }
}
