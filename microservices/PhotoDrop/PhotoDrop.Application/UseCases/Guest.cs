using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PhotoDrop.Application.Abstractions;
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

/// <summary>Allowed files (§ 4.4): photos always, videos only when the organizer turned them on.</summary>
public static class GuestFiles
{
    public static readonly IReadOnlyList<string> PhotoTypes = ["image/jpeg", "image/png", "image/heic", "image/heif", "image/webp"];
    public static readonly IReadOnlyList<string> VideoTypes = ["video/mp4", "video/quicktime"];

    public static IReadOnlyList<string> Accept(PhotoEvent photoEvent) =>
        photoEvent.AllowVideos ? [.. PhotoTypes, .. VideoTypes] : PhotoTypes;

    public static bool IsAllowed(PhotoEvent photoEvent, string mimeType) => Accept(photoEvent).Contains(mimeType);

    public static string Extension(string mimeType) => mimeType switch
    {
        "image/jpeg" => "jpg",
        "image/png" => "png",
        "image/heic" => "heic",
        "image/heif" => "heif",
        "image/webp" => "webp",
        "video/mp4" => "mp4",
        "video/quicktime" => "mov",
        _ => "bin",
    };

    /// <summary>
    /// Name in the cloud: <c>{yyyyMMdd-HHmmss}_{guest|Gosc}_{n}.{ext}</c>. Nothing of the guest's original file name is used
    /// but the type; the guest name keeps only letters and digits (no paths, no control characters).
    /// </summary>
    public static string CloudName(DateTime now, string? guestName, Guid uploadId, string mimeType)
    {
        var guest = new string((guestName ?? string.Empty).Where(c => char.IsLetterOrDigit(c) || c == '-').Take(30).ToArray());
        return $"{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}_{(guest.Length == 0 ? "Gosc" : guest)}_" +
               $"{uploadId.ToString("N")[^6..]}.{Extension(mimeType)}";
    }

    /// <summary>The guest's file name trimmed to its last segment, without control characters (kept for the organizer's list only).</summary>
    public static string CleanOriginalName(string fileName)
    {
        var name = fileName.Replace('\\', '/').Split('/').Last();
        name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return name.Length > Upload.OriginalNameMaxLength ? name[..Upload.OriginalNameMaxLength] : name;
    }
}

/// <summary>Loads the event of a guest code with the rate limits on unknown codes (§ 5.2) and the state checks.</summary>
public sealed class GuestEvents(IPhotoEventRepository events, RateLimiter rateLimiter, IOptions<PhotoDropConfiguration> options,
    TimeProvider timeProvider)
{
    public IPhotoEventRepository Events => events;
    public DateTime Now => timeProvider.GetUtcNow().UtcDateTime;
    public LimitsConfiguration Limits => options.Value.Limits;

    /// <summary>The event of a code, whatever its state; unknown codes count toward the per-IP limit and give 404.</summary>
    public async Task<PhotoEvent> FindAsync(string code, string clientKey, CancellationToken cancellationToken)
    {
        var photoEvent = CodeGenerator.IsWellFormed(code) ? await events.GetByCodeAsync(code, cancellationToken) : null;
        if (photoEvent is { OwnerSuspendedAt: not null })
        {
            // The organizer's account is deactivated or being deleted: unavailable, like an unknown code (no rate count).
            throw new EventNotFoundException();
        }

        if (photoEvent is null)
        {
            await rateLimiter.HitAsync($"unknown:{clientKey}", Limits.UnknownCodesPerMinutePerIp, TimeSpan.FromMinutes(1),
                cancellationToken);
            throw new EventNotFoundException();
        }

        return photoEvent;
    }

    /// <summary>An event that accepts photos now: 410 when closed, 503 when its cloud is lost.</summary>
    public async Task<(PhotoEvent Event, EventStorage Storage)> FindAcceptingAsync(string code, string clientKey,
        CancellationToken cancellationToken)
    {
        var photoEvent = await FindAsync(code, clientKey, cancellationToken);
        return (photoEvent, RequireAccepting(photoEvent));
    }

    public static EventStorage RequireAccepting(PhotoEvent photoEvent)
    {
        if (!photoEvent.IsActive)
        {
            throw new EventClosedException(photoEvent.Name);
        }

        return photoEvent.Storage is { Status: StorageStatus.Active, HasToken: true } storage
            ? storage
            : throw new StorageUnavailableException(photoEvent.Name);
    }

    /// <summary>Storage for finishing an upload: active, or closed less than 30 minutes ago for an upload started before (§ 3.1).</summary>
    public async Task<EventStorage> RequireFinishingAsync(PhotoEvent photoEvent, Upload upload, CancellationToken cancellationToken)
    {
        EventStorage storage;
        if (photoEvent.IsActive)
        {
            storage = RequireAccepting(photoEvent);
        }
        else
        {
            var inGrace = photoEvent.ClosedAt is { } closedAt && upload.CreatedAt < closedAt && Now <= closedAt + EventStorage.UploadGrace;
            storage = inGrace && photoEvent.Storage is { HasToken: true } kept ? kept : throw new EventClosedException(photoEvent.Name);
        }

        // The owner switched the folder (or the drive) after the upload had started: never touch the file, the guest sends it again.
        if (upload.FolderId != storage.FolderId)
        {
            upload.Reject("storageChanged", Now);
            await events.SaveChangesAsync(cancellationToken);
            throw new StorageChangedException();
        }

        return storage;
    }

    public async Task<Upload> GetUploadAsync(PhotoEvent photoEvent, Guid uploadId, Guid deviceId, CancellationToken cancellationToken)
    {
        var upload = await events.GetUploadAsync(photoEvent.Id, uploadId, cancellationToken);
        // Another device's upload id is "not found" too.
        if (upload is null || upload.DeviceId != deviceId)
        {
            throw new UploadNotFoundException();
        }

        return upload is { Status: UploadStatus.Rejected, RejectReason: "storageChanged" } ? throw new StorageChangedException() : upload;
    }

    public async Task<int?> RemainingAsync(PhotoEvent photoEvent, Guid deviceId, CancellationToken cancellationToken) =>
        photoEvent.PerDeviceLimit is { } limit
            ? Math.Max(0, limit - await events.CountDeviceUploadsAsync(photoEvent.Id, deviceId, cancellationToken))
            : null;

    /// <summary>The cloud refused the connection: the event goes to storage status error (guests see 503).</summary>
    public async Task<Exception> ConnectionLostAsync(PhotoEvent photoEvent, EventStorage storage, StorageException exception,
        CancellationToken cancellationToken)
    {
        if (exception.BreaksConnection)
        {
            storage.Failed(StorageCalls.CodeOf(exception.Kind));
            await events.SaveChangesAsync(cancellationToken);
        }

        return new StorageUnavailableException(photoEvent.Name);
    }
}

public sealed record GetGuestEvent(string Code, string ClientKey) : IQuery<GuestEventDto>;

public sealed class GetGuestEventHandler(GuestEvents guests, RateLimiter rateLimiter) : IQueryHandler<GetGuestEvent, GuestEventDto>
{
    public async Task<GuestEventDto> HandleAsync(GetGuestEvent query, CancellationToken cancellationToken)
    {
        await rateLimiter.HitAsync($"guest-read:{query.ClientKey}", guests.Limits.GuestEventReadsPerMinutePerIp, TimeSpan.FromMinutes(1),
            cancellationToken);
        var (photoEvent, _) = await guests.FindAcceptingAsync(query.Code, query.ClientKey, cancellationToken);
        return new GuestEventDto(photoEvent.Name, photoEvent.EventDate, photoEvent.OrganizerLabel, photoEvent.Greeting,
            photoEvent.CoverFileId is not null, photoEvent.GuestNameMode.ToValue(), photoEvent.PinHash is not null,
            new GuestLimitsDto(photoEvent.PerDeviceLimit, photoEvent.MaxPhotoBytes, photoEvent.AllowVideos ? photoEvent.MaxVideoBytes : null,
                GuestFiles.Accept(photoEvent)),
            photoEvent.ClosesAt);
    }
}

public sealed record GetGuestCover(string Code, string ClientKey) : IQuery<StorageContent?>;

public sealed class GetGuestCoverHandler(GuestEvents guests, StorageAccess access) : IQueryHandler<GetGuestCover, StorageContent?>
{
    public async Task<StorageContent?> HandleAsync(GetGuestCover query, CancellationToken cancellationToken)
    {
        var (photoEvent, storage) = await guests.FindAcceptingAsync(query.Code, query.ClientKey, cancellationToken);
        if (photoEvent.CoverFileId is not { } fileId)
        {
            return null;
        }

        try
        {
            var token = await access.AccessTokenAsync(storage, cancellationToken);
            return await access.Provider(storage.Provider).DownloadAsync(token, fileId, cancellationToken);
        }
        catch (StorageException)
        {
            return null;
        }
    }
}

public sealed record VerifyPin(string Code, string ClientKey, string Pin, Guid DeviceId) : IQuery<PinTokenDto>;

public sealed class VerifyPinHandler(GuestEvents guests, RateLimiter rateLimiter, PinProtection pins)
    : IQueryHandler<VerifyPin, PinTokenDto>
{
    public async Task<PinTokenDto> HandleAsync(VerifyPin command, CancellationToken cancellationToken)
    {
        var (photoEvent, _) = await guests.FindAcceptingAsync(command.Code, command.ClientKey, cancellationToken);
        var limits = guests.Limits;
        var bucket = $"pin:{photoEvent.Id:N}:{command.ClientKey}:{command.DeviceId:N}";
        // The device id comes from the client: the per-IP bucket of the event stops guessing with a new id every few tries.
        var ipBucket = $"pin-ip:{photoEvent.Id:N}:{command.ClientKey}";
        var (failed, left) = await rateLimiter.PeekAsync(bucket, cancellationToken);
        if (failed >= limits.PinAttempts)
        {
            throw new TooManyAttemptsException(left > TimeSpan.Zero ? left : limits.PinLockout);
        }

        var (failedFromIp, ipLeft) = await rateLimiter.PeekAsync(ipBucket, cancellationToken);
        if (failedFromIp >= limits.PinAttemptsPerIp)
        {
            throw new TooManyAttemptsException(ipLeft > TimeSpan.Zero ? ipLeft : limits.PinLockout);
        }

        if (photoEvent.PinHash is { } hash && !PinProtection.Verify(command.Pin, hash))
        {
            var count = await rateLimiter.CountAsync(bucket, limits.PinLockout, cancellationToken);
            var countFromIp = await rateLimiter.CountAsync(ipBucket, limits.PinLockout, cancellationToken);
            if (count >= limits.PinAttempts || countFromIp >= limits.PinAttemptsPerIp)
            {
                throw new TooManyAttemptsException(limits.PinLockout);
            }

            throw new InvalidPinException((int)Math.Min(limits.PinAttempts - count, limits.PinAttemptsPerIp - countFromIp));
        }

        await rateLimiter.ResetAsync(bucket, cancellationToken);
        var (token, expires) = pins.IssueToken(photoEvent.Id, command.DeviceId, photoEvent.PinHash ?? string.Empty);
        return new PinTokenDto(token, expires);
    }
}

public sealed record GetDeviceStatus(string Code, string ClientKey, Guid DeviceId) : IQuery<DeviceStatusDto>;

public sealed class GetDeviceStatusHandler(GuestEvents guests) : IQueryHandler<GetDeviceStatus, DeviceStatusDto>
{
    public async Task<DeviceStatusDto> HandleAsync(GetDeviceStatus query, CancellationToken cancellationToken)
    {
        var photoEvent = await guests.FindAsync(query.Code, query.ClientKey, cancellationToken);
        var done = await guests.Events.CountDoneDeviceUploadsAsync(photoEvent.Id, query.DeviceId, cancellationToken);
        return new DeviceStatusDto(done, await guests.RemainingAsync(photoEvent, query.DeviceId, cancellationToken));
    }
}

public sealed record BeginGuestUpload(string Code, string ClientKey, BeginUploadRequest Request) : IQuery<UploadStartDto>;

public sealed class BeginGuestUploadHandler(
    GuestEvents guests,
    RateLimiter rateLimiter,
    PinProtection pins,
    StorageAccess access,
    IPhotoDropCache cache,
    IOptions<PhotoDropConfiguration> options) : IQueryHandler<BeginGuestUpload, UploadStartDto>
{
    /// <summary>Upload sessions of Google live a week; the server-side state of a proxy upload as long.</summary>
    public static readonly TimeSpan StateLifetime = TimeSpan.FromDays(7);

    public async Task<UploadStartDto> HandleAsync(BeginGuestUpload command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        var limits = guests.Limits;
        await rateLimiter.HitAsync($"uploads:{command.ClientKey}", limits.UploadsPerMinutePerIp, TimeSpan.FromMinutes(1), cancellationToken);
        var (photoEvent, storage) = await guests.FindAcceptingAsync(command.Code, command.ClientKey, cancellationToken);
        await rateLimiter.HitAsync($"event-uploads:{photoEvent.Id:N}", limits.UploadsPerHourPerEvent, TimeSpan.FromHours(1),
            cancellationToken);

        if (photoEvent.PinHash is { } pinHash && !pins.IsValid(request.PinToken, photoEvent.Id, request.DeviceId, pinHash))
        {
            throw new PinRequiredException();
        }

        var guestName = string.IsNullOrWhiteSpace(request.GuestName) || photoEvent.GuestNameMode == GuestNameMode.Hidden
            ? null
            : request.GuestName.Trim();
        if (photoEvent.GuestNameMode == GuestNameMode.Required && guestName is null)
        {
            throw new GuestNameRequiredException();
        }

        if (!GuestFiles.IsAllowed(photoEvent, request.MimeType))
        {
            throw new FileTypeNotAllowedException();
        }

        var max = request.MimeType.StartsWith("video/", StringComparison.Ordinal) ? photoEvent.MaxVideoBytes : photoEvent.MaxPhotoBytes;
        if (request.Size > max)
        {
            throw new FileTooLargeException(max);
        }

        if (photoEvent.PerDeviceLimit is { } limit
            && await guests.Events.CountDeviceUploadsAsync(photoEvent.Id, request.DeviceId, cancellationToken) >= limit)
        {
            throw new DeviceLimitReachedException(limit);
        }

        var now = guests.Now;
        var provider = access.Provider(storage.Provider);
        var upload = new Upload(photoEvent.Id, request.DeviceId, guestName, GuestFiles.CleanOriginalName(request.FileName),
            request.MimeType, request.Size, provider.PreferredMode, storage.FolderId, now);
        var spec = new UploadSpec(storage.FolderId, GuestFiles.CloudName(now, guestName, upload.Id, request.MimeType), request.MimeType,
            request.Size, upload.Id.ToString(), options.Value.AppOrigin);

        UploadTarget target;
        try
        {
            var token = await access.AccessTokenAsync(storage, cancellationToken);
            target = await provider.BeginUploadAsync(token, spec, cancellationToken);
        }
        catch (StorageException exception)
        {
            throw await guests.ConnectionLostAsync(photoEvent, storage, exception, cancellationToken);
        }

        upload.UseMode(target.Mode);
        guests.Events.AddUpload(upload);
        await guests.Events.SaveChangesAsync(cancellationToken);
        await cache.SetAsync(CacheKeys.UploadState(upload.Id), UploadStates.Write(access, spec, target.ProviderState), StateLifetime,
            cancellationToken);

        // The session URL goes to the browser and is forgotten here: not logged, not stored (§ 4.4).
        return new UploadStartDto(upload.Id, target.Mode.ToValue(), target.Url, target.Method,
            target.Mode == UploadMode.Direct ? target.Headers : null, target.ChunkSize);
    }
}

/// <summary>Server-side state of an upload between requests: the cloud file name and the (protected) provider state.</summary>
internal static class UploadStates
{
    public static string Write(StorageAccess access, UploadSpec spec, string? providerState) =>
        access.Protect(System.Text.Json.JsonSerializer.Serialize(new Stored(spec.FileName, spec.Origin, providerState)));

    public static async Task<(UploadSpec Spec, string? ProviderState)?> ReadAsync(IPhotoDropCache cache, StorageAccess access,
        EventStorage storage, Upload upload, CancellationToken cancellationToken)
    {
        var raw = await cache.GetAsync(CacheKeys.UploadState(upload.Id), cancellationToken);
        if (raw is null || !access.TryUnprotect(raw, out var json) || System.Text.Json.JsonSerializer.Deserialize<Stored>(json) is not { } stored)
        {
            return null;
        }

        return (new UploadSpec(storage.FolderId, stored.FileName, upload.MimeType, upload.DeclaredBytes, upload.Id.ToString(),
            stored.Origin), stored.ProviderState);
    }

    private sealed record Stored(string FileName, string Origin, string? ProviderState);
}

public sealed record CompleteGuestUpload(string Code, string ClientKey, Guid UploadId, Guid DeviceId) : IQuery<UploadCompletedDto>;

/// <summary>
/// Step 5 of § 4.4: the server looks the file up in the cloud by the upload's marker (not by an id from the client) and
/// rejects and deletes it when its folder, size or type differ from the declaration.
/// </summary>
public sealed class CompleteGuestUploadHandler(
    GuestEvents guests,
    StorageAccess access,
    IPhotoDropCache cache,
    ILogger<CompleteGuestUploadHandler> logger) : IQueryHandler<CompleteGuestUpload, UploadCompletedDto>
{
    public async Task<UploadCompletedDto> HandleAsync(CompleteGuestUpload command, CancellationToken cancellationToken)
    {
        var photoEvent = await guests.FindAsync(command.Code, command.ClientKey, cancellationToken);
        var upload = await guests.GetUploadAsync(photoEvent, command.UploadId, command.DeviceId, cancellationToken);
        if (upload.Status == UploadStatus.Done)
        {
            return await CountsAsync(photoEvent, command.DeviceId, cancellationToken);
        }

        if (upload.Status != UploadStatus.Pending)
        {
            throw new UploadRejectedException(upload.RejectReason ?? "expired");
        }

        var storage = await guests.RequireFinishingAsync(photoEvent, upload, cancellationToken);
        var state = await UploadStates.ReadAsync(cache, access, storage, upload, cancellationToken)
                    ?? throw new UploadRejectedException("expired");
        var provider = access.Provider(storage.Provider);

        StoredFile? file;
        string token;
        try
        {
            token = await access.AccessTokenAsync(storage, cancellationToken);
            file = await provider.FindUploadAsync(token, state.Spec, state.ProviderState, cancellationToken);
        }
        catch (StorageException exception)
        {
            throw await guests.ConnectionLostAsync(photoEvent, storage, exception, cancellationToken);
        }

        if (file is null)
        {
            throw new UploadNotFinishedException();
        }

        var reason = file.ParentId is not null && file.ParentId != storage.FolderId ? "folder"
            : file.Size != upload.DeclaredBytes ? "size"
            : !GuestFiles.IsAllowed(photoEvent, file.MimeType) || !SameKind(file.MimeType, upload.MimeType) ? "type"
            : null;
        var now = guests.Now;
        if (reason is not null)
        {
            try
            {
                await provider.DeleteAsync(token, file.Id, cancellationToken);
            }
            catch (StorageException exception)
            {
                logger.LogWarning("Deleting rejected upload {UploadId} failed ({Kind})", upload.Id, exception.Kind);
            }

            upload.Reject(reason, now);
            await guests.Events.SaveChangesAsync(cancellationToken);
            await cache.RemoveAsync(CacheKeys.UploadState(upload.Id), cancellationToken);
            logger.LogInformation("Upload {UploadId} rejected: {Reason}", upload.Id, reason);
            throw new UploadRejectedException(reason);
        }

        upload.Complete(file.Id, file.WebViewLink, now);
        photoEvent.UploadFinished();
        await guests.Events.SaveChangesAsync(cancellationToken);
        await cache.RemoveAsync(CacheKeys.UploadState(upload.Id), cancellationToken);
        await cache.RemoveAsync(CacheKeys.Summary(photoEvent.OwnerUserId), cancellationToken);
        return await CountsAsync(photoEvent, command.DeviceId, cancellationToken);
    }

    /// <summary>Clouds may report HEIF for HEIC and the like: the major type and the photo/video kind must match.</summary>
    private static bool SameKind(string actual, string declared) =>
        actual == declared || (actual.StartsWith("image/hei", StringComparison.Ordinal) && declared.StartsWith("image/hei", StringComparison.Ordinal));

    private async Task<UploadCompletedDto> CountsAsync(PhotoEvent photoEvent, Guid deviceId, CancellationToken cancellationToken) =>
        new(UploadStatus.Done.ToValue(), await guests.Events.CountDoneDeviceUploadsAsync(photoEvent.Id, deviceId, cancellationToken),
            await guests.RemainingAsync(photoEvent, deviceId, cancellationToken));
}

public sealed record AbortGuestUpload(string Code, string ClientKey, Guid UploadId, Guid DeviceId) : ICommand;

public sealed class AbortGuestUploadHandler(GuestEvents guests, IPhotoDropCache cache) : ICommandHandler<AbortGuestUpload>
{
    public async Task HandleAsync(AbortGuestUpload command, CancellationToken cancellationToken)
    {
        var photoEvent = await guests.FindAsync(command.Code, command.ClientKey, cancellationToken);
        var upload = await guests.GetUploadAsync(photoEvent, command.UploadId, command.DeviceId, cancellationToken);
        if (upload.Status != UploadStatus.Pending)
        {
            return;
        }

        upload.Abort(guests.Now);
        await guests.Events.SaveChangesAsync(cancellationToken);
        await cache.RemoveAsync(CacheKeys.UploadState(upload.Id), cancellationToken);
    }
}

public sealed record UploadGuestChunk(string Code, string ClientKey, Guid UploadId, Guid DeviceId, long Offset, Stream Body, long Length)
    : IQuery<UploadProgressDto>;

/// <summary>Variant B (§ 4.4a): streams one chunk to the cloud; the first one must start with the signature of the declared type.</summary>
public sealed class UploadGuestChunkHandler(GuestEvents guests, StorageAccess access, IPhotoDropCache cache,
    ILogger<UploadGuestChunkHandler> logger) : IQueryHandler<UploadGuestChunk, UploadProgressDto>
{
    public const int SignatureBytes = 16;

    public async Task<UploadProgressDto> HandleAsync(UploadGuestChunk command, CancellationToken cancellationToken)
    {
        var photoEvent = await guests.FindAsync(command.Code, command.ClientKey, cancellationToken);
        var upload = await guests.GetUploadAsync(photoEvent, command.UploadId, command.DeviceId, cancellationToken);
        if (upload.Status != UploadStatus.Pending || upload.Mode != UploadMode.Proxy)
        {
            throw new UploadNotFoundException();
        }

        var storage = await guests.RequireFinishingAsync(photoEvent, upload, cancellationToken);
        var state = await UploadStates.ReadAsync(cache, access, storage, upload, cancellationToken);
        if (state?.ProviderState is not { } providerState)
        {
            throw new UploadRejectedException("expired");
        }

        var body = command.Body;
        if (command.Offset == 0)
        {
            var head = new byte[Math.Min(SignatureBytes, command.Length)];
            await body.ReadExactlyAsync(head, cancellationToken);
            if (!FileSignatures.Matches(upload.MimeType, head))
            {
                upload.Reject("type", guests.Now);
                await guests.Events.SaveChangesAsync(cancellationToken);
                await cache.RemoveAsync(CacheKeys.UploadState(upload.Id), cancellationToken);
                logger.LogInformation("Upload {UploadId} rejected: signature does not match the declared type", upload.Id);
                throw new UploadRejectedException("type");
            }

            body = new PrefixedStream(head, body);
        }

        try
        {
            var token = await access.AccessTokenAsync(storage, cancellationToken);
            var result = await access.Provider(storage.Provider)
                .UploadChunkAsync(token, providerState, command.Offset, upload.DeclaredBytes, body, command.Length, cancellationToken);
            return new UploadProgressDto(result.ReceivedBytes);
        }
        catch (StorageException exception)
        {
            throw await guests.ConnectionLostAsync(photoEvent, storage, exception, cancellationToken);
        }
    }
}

public sealed record GetGuestUploadProgress(string Code, string ClientKey, Guid UploadId, Guid DeviceId) : IQuery<UploadProgressDto>;

public sealed class GetGuestUploadProgressHandler(GuestEvents guests, StorageAccess access, IPhotoDropCache cache)
    : IQueryHandler<GetGuestUploadProgress, UploadProgressDto>
{
    public async Task<UploadProgressDto> HandleAsync(GetGuestUploadProgress query, CancellationToken cancellationToken)
    {
        var photoEvent = await guests.FindAsync(query.Code, query.ClientKey, cancellationToken);
        var upload = await guests.GetUploadAsync(photoEvent, query.UploadId, query.DeviceId, cancellationToken);
        var storage = await guests.RequireFinishingAsync(photoEvent, upload, cancellationToken);
        var state = await UploadStates.ReadAsync(cache, access, storage, upload, cancellationToken);
        if (state?.ProviderState is not { } providerState)
        {
            throw new UploadRejectedException("expired");
        }

        var token = await StorageCalls.RunAsync(() => access.AccessTokenAsync(storage, cancellationToken));
        var received = await StorageCalls.RunAsync(() =>
            access.Provider(storage.Provider).GetReceivedBytesAsync(token, providerState, cancellationToken));
        return new UploadProgressDto(received);
    }
}

/// <summary>The already read first bytes followed by the rest of the request body, without buffering the body.</summary>
internal sealed class PrefixedStream(byte[] prefix, Stream rest) : Stream
{
    private int _position;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (_position < prefix.Length)
        {
            var n = Math.Min(buffer.Length, prefix.Length - _position);
            prefix.AsSpan(_position, n).CopyTo(buffer);
            _position += n;
            return n;
        }

        return rest.Read(buffer);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_position < prefix.Length)
        {
            var n = Math.Min(buffer.Length, prefix.Length - _position);
            prefix.AsMemory(_position, n).CopyTo(buffer);
            _position += n;
            return n;
        }

        return await rest.ReadAsync(buffer, cancellationToken);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
