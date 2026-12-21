using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Application.Services;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Repositories;
using PhotoDrop.Core.Storage;
using PhotoDrop.Infrastructure.Caching;
using PhotoDrop.Infrastructure.Security;

namespace FrTech.PhotoDrop.Tests.Unit;

/// <summary>A cloud whose every step can be made to fail; records revokes, writes and deletes.</summary>
internal sealed class ScriptedStorage(StorageProviderKey key = StorageProviderKey.Google) : IStorageProvider
{
    public const string FolderId = "folder-1";

    public StorageProviderKey Key => key;
    public UploadMode PreferredMode { get; set; } = UploadMode.Direct;
    public bool RevokeEndsWholeGrant => key == StorageProviderKey.Google;
    public bool CanRevoke => true;

    public string AccessToken { get; set; } = "access-token-secret";
    public string SessionUrl { get; set; } = "https://upload.example/session-secret";
    public bool RefreshFails { get; set; }
    /// <summary>Thrown by a refresh as is (a token that cannot be read, a broken key): not a storage verdict.</summary>
    public Exception? RefreshThrows { get; set; }
    public StorageErrorKind? FolderFails { get; set; }
    public StorageErrorKind? WriteFails { get; set; }
    public StorageErrorKind? BeginFails { get; set; }
    public bool DeleteFails { get; set; }
    /// <summary>File ids whose delete fails with the given kind (the others succeed).</summary>
    public Dictionary<string, StorageErrorKind> DeleteFailsFor { get; } = [];
    /// <summary>The cloud has no picture (null) or fails with this kind.</summary>
    public StorageErrorKind? PictureFails { get; set; }
    public StorageErrorKind? QuotaFails { get; set; }
    public StorageQuota Quota { get; set; } = new(0, 15L * 1024 * 1024 * 1024);
    public Func<UploadSpec, StoredFile?> Find { get; set; } = spec => new StoredFile("file-1", spec.Size, spec.MimeType, spec.FolderId, null);

    public List<string> Revoked { get; } = [];
    public List<string> Deleted { get; } = [];
    public List<string> Written { get; } = [];
    public int Refreshes { get; private set; }

    public string BuildAuthorizationUrl(string state, string codeChallenge, string redirectUri) => $"https://consent.example/?state={state}";

    public Task<OAuthGrant> ExchangeCodeAsync(string code, string codeVerifier, string redirectUri, CancellationToken cancellationToken) =>
        Task.FromResult(new OAuthGrant("refresh-" + code, AccessToken, DateTime.UtcNow.AddHours(1), ["drive.file"], "a@example.com", "subject-1"));

    public Task<AccessGrant> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        Refreshes++;
        if (RefreshThrows is not null)
        {
            throw RefreshThrows;
        }

        return RefreshFails || Revoked.Contains(refreshToken)
            ? throw new StorageException(StorageErrorKind.TokenInvalid, "revoked")
            : Task.FromResult(new AccessGrant(AccessToken, DateTime.UtcNow.AddHours(1)));
    }

    public Task RevokeAsync(string refreshToken, CancellationToken cancellationToken)
    {
        Revoked.Add(refreshToken);
        return Task.CompletedTask;
    }

    public bool ScopesAreMinimal(IReadOnlyCollection<string> grantedScopes) => grantedScopes.SequenceEqual(["drive.file"]);

    public Task<StorageFolder> EnsureEventFolderAsync(string accessToken, string? folderId, string name, CancellationToken cancellationToken) =>
        FolderFails is { } kind
            ? throw new StorageException(kind, "folder")
            : Task.FromResult(new StorageFolder(folderId ?? FolderId, name, null));

    public Task<IReadOnlyList<StorageFolder>> ListOwnFoldersAsync(string accessToken, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StorageFolder>>([new StorageFolder(FolderId, "Wesele", null)]);

    public Task<StorageQuota> GetQuotaAsync(string accessToken, CancellationToken cancellationToken) =>
        QuotaFails is { } kind ? throw new StorageException(kind, "quota") : Task.FromResult(Quota);

    public Task<string> WriteFileAsync(string accessToken, string folderId, string name, string mimeType, byte[] content,
        CancellationToken cancellationToken)
    {
        if (WriteFails is { } kind)
        {
            throw new StorageException(kind, "write");
        }

        Written.Add(name);
        return Task.FromResult("server-file-" + Written.Count);
    }

    public Task<UploadTarget> BeginUploadAsync(string accessToken, UploadSpec spec, CancellationToken cancellationToken) =>
        BeginFails is { } kind
            ? throw new StorageException(kind, "begin")
            : Task.FromResult(new UploadTarget(PreferredMode, PreferredMode == UploadMode.Direct ? SessionUrl : null,
                PreferredMode == UploadMode.Direct ? "PUT" : null, new Dictionary<string, string>(), 8 * 1024 * 1024, SessionUrl));

    public Task<ChunkResult> UploadChunkAsync(string accessToken, string providerState, long offset, long totalSize, Stream chunk,
        long chunkLength, CancellationToken cancellationToken) =>
        Task.FromResult(new ChunkResult(offset + chunkLength, offset + chunkLength >= totalSize));

    public Task<long> GetReceivedBytesAsync(string accessToken, string providerState, CancellationToken cancellationToken) =>
        Task.FromResult(0L);

    public Task<StoredFile?> FindUploadAsync(string accessToken, UploadSpec spec, string? providerState, CancellationToken cancellationToken) =>
        Task.FromResult(Find(spec));

    private int _runningDeletes;
    private int _maxConcurrentDeletes;

    /// <summary>Makes each delete take a while, so parallel calls overlap.</summary>
    public TimeSpan DeleteDelay { get; set; }

    public int MaxConcurrentDeletes => _maxConcurrentDeletes;

    public async Task DeleteAsync(string accessToken, string fileId, CancellationToken cancellationToken)
    {
        if (DeleteFails)
        {
            throw new StorageException(StorageErrorKind.Failed, "delete");
        }

        var running = Interlocked.Increment(ref _runningDeletes);
        try
        {
            int seen;
            while (running > (seen = Volatile.Read(ref _maxConcurrentDeletes)) && Interlocked.CompareExchange(ref _maxConcurrentDeletes, running, seen) != seen)
            {
            }

            if (DeleteDelay > TimeSpan.Zero)
            {
                await Task.Delay(DeleteDelay, cancellationToken);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _runningDeletes);
        }

        if (DeleteFailsFor.TryGetValue(fileId, out var kind))
        {
            throw new StorageException(kind, "delete");
        }

        lock (Deleted)
        {
            Deleted.Add(fileId);
        }
    }

    public Task<StorageContent?> GetThumbnailAsync(string accessToken, string fileId, CancellationToken cancellationToken) =>
        Picture("thumbnail", fileId);

    public Task<StorageContent?> GetPreviewAsync(string accessToken, string fileId, CancellationToken cancellationToken) =>
        Picture("preview", fileId);

    /// <summary>Pictures asked for, as <c>thumbnail:{file}</c> or <c>preview:{file}</c>.</summary>
    public List<string> PictureRequests { get; } = [];

    private Task<StorageContent?> Picture(string kind, string fileId)
    {
        PictureRequests.Add($"{kind}:{fileId}");
        return PictureFails is { } failure
            ? throw new StorageException(failure, "picture")
            : Task.FromResult<StorageContent?>(new StorageContent(new MemoryStream(System.Text.Encoding.ASCII.GetBytes($"{kind}:{fileId}")),
                "image/jpeg"));
    }

    public Task<StorageContent?> DownloadAsync(string accessToken, string fileId, CancellationToken cancellationToken) =>
        Task.FromResult<StorageContent?>(null);
}

internal sealed class FakeProviders(params IStorageProvider[] providers) : IStorageProviders
{
    public IReadOnlyList<IStorageProvider> Enabled => providers;
    public IStorageProvider? Find(StorageProviderKey key) => providers.FirstOrDefault(p => p.Key == key);
    public IStorageProvider? FindAny(StorageProviderKey key) => Find(key);
}

internal sealed class MemoryConnections : IPendingConnectionRepository
{
    public List<PendingConnection> Items { get; } = [];

    public Task<PendingConnection?> GetOwnedAsync(Guid ownerUserId, Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(c => c.Id == id && c.OwnerUserId == ownerUserId));

    public void Add(PendingConnection connection) => Items.Add(connection);
    public void Remove(PendingConnection connection) => Items.Remove(connection);

    public Task<IReadOnlyList<PendingConnection>> ListExpiredAsync(DateTime now, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PendingConnection>>(Items.Where(c => c.ExpiresAt <= now).Take(limit).ToList());

    public Task<IReadOnlyList<PendingConnection>> ListByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PendingConnection>>(Items.Where(c => c.OwnerUserId == ownerUserId).ToList());

    public Task SaveChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed class MemoryEvents(MemoryConnections connections) : IPhotoEventRepository
{
    public List<PhotoEvent> Items { get; } = [];
    public List<Upload> Uploads { get; } = [];
    public int Saves { get; private set; }

    private IEnumerable<Upload> DoneAnyFolder => Uploads.Where(u => u.Status == UploadStatus.Done);

    // Like the PostgreSQL query: only the current folder of the event counts.
    private IEnumerable<Upload> Done => DoneAnyFolder.Where(u => Items.Any(e => e.Id == u.EventId && e.Storage?.FolderId == u.FolderId));

    public Task<int> CountFolderUploadsAsync(Guid eventId, string folderId, CancellationToken cancellationToken) =>
        Task.FromResult(DoneAnyFolder.Count(u => u.EventId == eventId && u.FolderId == folderId));

    public Task<PhotoEvent?> GetOwnedAsync(Guid ownerUserId, Guid eventId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(e => e.Id == eventId && e.OwnerUserId == ownerUserId));

    public Task<PhotoEvent?> GetByCodeAsync(string code, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(e => e.Code == code));

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) => Task.FromResult(Items.Any(e => e.Code == code));

    public void Add(PhotoEvent photoEvent) => Items.Add(photoEvent);

    public void Remove(PhotoEvent photoEvent)
    {
        Items.Remove(photoEvent);
        Uploads.RemoveAll(u => u.EventId == photoEvent.Id);
    }

    public Task<IReadOnlyList<EventListRow>> ListAsync(Guid ownerUserId, IReadOnlyCollection<EventStatus> statuses, string? query, EventCursor? after, int limit,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EventListRow>>(Items.Where(e => e.OwnerUserId == ownerUserId && statuses.Contains(e.Status))
            .OrderByDescending(e => e.CreatedAt).Take(limit).Select(e => new EventListRow(e, Done.Count(u => u.EventId == e.Id), 0)).ToList());

    public Task<EventCountsDto> CountAsync(Guid ownerUserId, string? query, CancellationToken cancellationToken)
    {
        var owned = Items.Where(e => e.OwnerUserId == ownerUserId).ToList();
        return Task.FromResult(new EventCountsDto(owned.Count(e => e.Status == EventStatus.Active), owned.Count(e => e.Status == EventStatus.Closed),
            owned.Count(e => e.Status == EventStatus.Archived)));
    }

    public Task<EventStatsDto> GetStatsAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var done = Done.Where(u => u.EventId == eventId).ToList();
        return Task.FromResult(new EventStatsDto(done.Count, done.Select(u => u.DeviceId).Distinct().Count(), done.Sum(u => u.DeclaredBytes),
            done.Max(u => u.CompletedAt)));
    }

    public Task<EventFullStatsDto> GetFullStatsAsync(Guid eventId, CancellationToken cancellationToken) =>
        Task.FromResult(new EventFullStatsDto(0, 0, 0, 0, null, []));

    public Task<PhotoDropSummaryDto> GetSummaryAsync(Guid ownerUserId, DateTime todayStart, CancellationToken cancellationToken) =>
        Task.FromResult(new PhotoDropSummaryDto(Items.Count(e => e.OwnerUserId == ownerUserId && e.IsActive), 0, 0, []));

    public Task<bool> AccountStillUsedAsync(Guid ownerUserId, StorageProviderKey provider, string accountSubject, Guid? exceptEventId,
        Guid? exceptConnectionId, CancellationToken cancellationToken) =>
        Task.FromResult(
            Items.Any(e => e.OwnerUserId == ownerUserId && e.Id != exceptEventId && e.Storage is { HasToken: true } s
                           && s.Provider == provider && s.AccountSubject == accountSubject)
            || connections.Items.Any(c => c.OwnerUserId == ownerUserId && c.Id != exceptConnectionId && c.Provider == provider
                                          && c.AccountSubject == accountSubject));

    public Task<IReadOnlyList<PhotoEvent>> ListDueForAutoCloseAsync(DateTime now, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PhotoEvent>>(Items.Where(e => e.IsActive && e.ClosesAt <= now).ToList());

    public Task<IReadOnlyList<PhotoEvent>> ListEndRemindersDueAsync(DateTime now, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PhotoEvent>>(Items
            .Where(e => e.EndReminderEnabled && e.EndReminderSentAt is null && e.IsActive && e.OwnerSuspendedAt is null
                        && e.ClosesAt > now && e.ClosesAt <= now + PhotoEvent.EndReminderLead)
            .OrderBy(e => e.ClosesAt).Take(limit).ToList());

    public Task<IReadOnlyList<PhotoEvent>> ListTokensToForgetAsync(DateTime now, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PhotoEvent>>(Items.Where(e => e.Storage is { HasToken: true, RevokeAfter: { } after } && after <= now)
            .OrderBy(e => e.Storage!.RevokeAfter).ThenBy(e => e.Id).Take(limit).ToList());

    // Same condition, order and limit as the PostgreSQL query: the batch is cut after the filter, not before it.
    public Task<IReadOnlyList<PhotoEvent>> ListToNotifyAsync(DateTime summarySentBefore, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PhotoEvent>>(Items
            .Where(e => (e.UnnotifiedUploads > 0 && (!e.NotifyOwner || e.LastNotifiedAt is null || e.LastNotifiedAt <= summarySentBefore))
                        || e.Storage is { Status: StorageStatus.Error, ErrorNotifiedAt: null }
                        || e.Storage is { LowSpace: true, LowSpaceNotifiedAt: null, Status: StorageStatus.Active })
            .OrderBy(e => e.Id).Take(limit).ToList());

    public Task<IReadOnlyList<PhotoEvent>> ListActiveWithStorageAsync(Guid? afterId, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PhotoEvent>>(Items.Where(e => e.IsActive && e.Storage is { HasToken: true } && (afterId is null || e.Id.CompareTo(afterId.Value) > 0))
            .OrderBy(e => e.Id).Take(limit).ToList());

    public Task<IReadOnlyList<PhotoEvent>> ListByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PhotoEvent>>(Items.Where(e => e.OwnerUserId == ownerUserId).ToList());

    public void AddUpload(Upload upload) => Uploads.Add(upload);

    public Task<Upload?> GetUploadAsync(Guid eventId, Guid uploadId, CancellationToken cancellationToken) =>
        Task.FromResult(Uploads.SingleOrDefault(u => u.Id == uploadId && u.EventId == eventId));

    public Task<IReadOnlyList<Upload>> GetUploadsAsync(Guid eventId, IReadOnlyCollection<Guid> uploadIds,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Upload>>(Uploads.Where(u => u.EventId == eventId && uploadIds.Contains(u.Id)).ToList());

    public Task<int> CountDeviceUploadsAsync(Guid eventId, Guid deviceId, CancellationToken cancellationToken) =>
        Task.FromResult(Uploads.Count(u => u.EventId == eventId && u.DeviceId == deviceId
                                           && u.Status is UploadStatus.Pending or UploadStatus.Done));

    public Task<int> CountDoneDeviceUploadsAsync(Guid eventId, Guid deviceId, CancellationToken cancellationToken) =>
        Task.FromResult(DoneAnyFolder.Count(u => u.EventId == eventId && u.DeviceId == deviceId));

    public Task<IReadOnlyList<Upload>> ListUploadsAsync(Guid eventId, UploadCursor? after, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Upload>>(Done.Where(u => u.EventId == eventId).Take(limit).ToList());

    public Task<int> ExpirePendingUploadsAsync(DateTime olderThan, DateTime now, CancellationToken cancellationToken)
    {
        var stale = Uploads.Where(u => u.Status == UploadStatus.Pending && u.CreatedAt < olderThan).ToList();
        stale.ForEach(u => u.Expire(now));
        return Task.FromResult(stale.Count);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Saves++;
        return Task.CompletedTask;
    }
}

/// <summary>Keeps the reminders instead of queueing them; a script decides what the owner lookup answers.</summary>
internal sealed class RecordingEndReminderSender : IEndReminderSender
{
    public List<EndReminderMail> Queued { get; } = [];

    /// <summary>Called for every attempt: return false for "no verified owner", throw for "Identity is down".</summary>
    public Func<EndReminderMail, bool> Script { get; set; } = _ => true;

    public int Attempts { get; private set; }

    public Task<bool> QueueAsync(EndReminderMail mail, CancellationToken cancellationToken)
    {
        Attempts++;
        var queued = Script(mail);
        if (queued)
        {
            Queued.Add(mail);
        }

        return Task.FromResult(queued);
    }
}

internal sealed class RecordingNotifier : IOwnerNotifier
{
    public List<(Guid Owner, string Title, string Text, string Key, IReadOnlyDictionary<string, string> Parameters)> Sent { get; } = [];

    public Task NotifyAsync(Guid ownerUserId, OwnerMessage message, string? link, CancellationToken cancellationToken)
    {
        Sent.Add((ownerUserId, message.Title, message.Text, message.Key, message.Parameters));
        return Task.CompletedTask;
    }
}

/// <summary>All PhotoDrop services wired with fakes around one scripted cloud per provider.</summary>
internal sealed class TestEnvironment
{
    public static readonly Guid Owner = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public const string Client = "203.0.113.7";

    public TestEnvironment(params ScriptedStorage[] storages)
    {
        Storages = storages.Length == 0 ? [new ScriptedStorage()] : storages;
        Time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        Configuration = new PhotoDropConfiguration
        {
            PublicBaseUrl = "https://api.example",
            AppOrigin = "https://app.example",
            TokenEncryption = new TokenEncryptionConfiguration
            {
                CurrentKeyId = "k1",
                Keys = new Dictionary<string, string> { ["k1"] = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)i).ToArray()) },
            },
        };
        Options = Microsoft.Extensions.Options.Options.Create(Configuration);
        Cache = new MemoryPhotoDropCache(Time);
        Protector = new AesGcmTokenProtector(Options);
        Connections = new MemoryConnections();
        Events = new MemoryEvents(Connections);
        Providers = new FakeProviders(Storages.Cast<IStorageProvider>().ToArray());
        Access = new StorageAccess(Providers, Protector, Cache, Time);
        Revoker = new TokenRevoker(Access, Protector, Events, NullLogger<TokenRevoker>.Instance);
        Tester = new ConnectionTester(Access, Cache, Options, Time, NullLogger<ConnectionTester>.Instance);
        RateLimiter = new RateLimiter(Cache);
        Pins = new PinProtection(Options, Time);
        Pending = new PendingConnections(Connections, Time);
        EventServices = new EventServices(Events, Cache, Options, Time);
        Guests = new GuestEvents(Events, RateLimiter, Options, Time);
    }

    public ScriptedStorage[] Storages { get; }
    public ScriptedStorage Storage => Storages[0];
    public FakeTimeProvider Time { get; }
    public DateTime Now => Time.GetUtcNow().UtcDateTime;
    public PhotoDropConfiguration Configuration { get; }
    public IOptions<PhotoDropConfiguration> Options { get; }
    public MemoryPhotoDropCache Cache { get; }
    public AesGcmTokenProtector Protector { get; }
    public MemoryConnections Connections { get; }
    public MemoryEvents Events { get; }
    public FakeProviders Providers { get; }
    public StorageAccess Access { get; }
    public TokenRevoker Revoker { get; }
    public ConnectionTester Tester { get; }
    public RateLimiter RateLimiter { get; }
    public PinProtection Pins { get; }
    public PendingConnections Pending { get; }
    public EventServices EventServices { get; }
    public GuestEvents Guests { get; }
    public RecordingNotifier Notifier { get; } = new();

    /// <summary>A wizard connection with an encrypted refresh token, a folder and (optionally) a passed test.</summary>
    public PendingConnection Connection(bool tested = true, string refreshToken = "refresh-1", StorageProviderKey? provider = null,
        string subject = "subject-1", Guid? owner = null)
    {
        var (ciphertext, keyId) = Protector.Protect(refreshToken);
        var connection = new PendingConnection(owner ?? Owner, provider ?? Storage.Key, "a@example.com", subject, ciphertext, keyId,
            "drive.file", null, Now);
        connection.ChooseFolder(ScriptedStorage.FolderId, "Wesele", null);
        if (tested)
        {
            connection.Tested(new ConnectionTestResult(true, Now, []));
        }

        Connections.Add(connection);
        return connection;
    }

    public CreateEventHandler CreateHandler() => new(EventServices, Pending, Connections);

    public async Task<PhotoEvent> CreateEventAsync(PendingConnection? connection = null, string? pin = null, int? perDevice = null,
        string guestNameMode = "optional", bool allowVideos = false, DateTime? closesAt = null)
    {
        connection ??= Connection();
        var dto = await CreateHandler().HandleAsync(new CreateEvent(connection.OwnerUserId, new global::PhotoDrop.Application.Requests.CreatePhotoEventRequest(
            "Wesele Ani i Tomka", null, "Ania i Tomek", null, connection.Id,
            new global::PhotoDrop.Application.Requests.EventRulesRequest(closesAt, guestNameMode, perDevice, allowVideos, pin, true))),
            CancellationToken.None);
        return Events.Items.Single(e => e.Id == dto.Id);
    }
}
