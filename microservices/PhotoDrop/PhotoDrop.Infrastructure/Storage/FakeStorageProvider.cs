using System.Collections.Concurrent;
using System.Text.Json;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Storage;

namespace PhotoDrop.Infrastructure.Storage;

/// <summary>
/// Development stand-in for a cloud (SPIKE B-0): OAuth through a local consent page, files in a temp directory, resumable
/// uploads through <c>/PhotoDrop/dev/fake-storage/{session}</c> with Google's <c>Content-Range</c> protocol.
/// Registered only in Development (the registry refuses it elsewhere).
/// <para>
/// Folder names can trigger failures for tests: <c>[full]</c> (no space), <c>[nowrite]</c> (writes fail),
/// <c>[blocked]</c> (the browser upload is refused).
/// </para>
/// </summary>
internal sealed class FakeStorageProvider(FakeStorageStore store, PhotoDropConfiguration configuration)
    : IStorageProvider
{
    public const string AllowCode = "fake-ok";
    public const string WideScopeCode = "fake-wide";

    public StorageProviderKey Key => StorageProviderKey.Google;

    public UploadMode PreferredMode => UploadMode.Direct;

    public bool RevokeEndsWholeGrant => true;
    public bool CanRevoke => true;

    private string KeyValue => Key.ToValue();
    private string Subject => $"fake-{KeyValue}-account";

    public string BuildAuthorizationUrl(string state, string codeChallenge, string redirectUri) =>
        $"{configuration.PublicBaseUrl}/PhotoDrop/dev/fake-oauth/{KeyValue}/authorize?state={Uri.EscapeDataString(state)}" +
        $"&redirect_uri={Uri.EscapeDataString(redirectUri)}&code_challenge={Uri.EscapeDataString(codeChallenge)}";

    public Task<OAuthGrant> ExchangeCodeAsync(string code, string codeVerifier, string redirectUri, CancellationToken cancellationToken)
    {
        var scopes = code switch
        {
            AllowCode => ScopeRules.GoogleRequested,
            WideScopeCode => [.. ScopeRules.GoogleRequested, "fake.full-drive"],
            _ => throw new StorageException(StorageErrorKind.TokenInvalid, "Fake: unknown authorization code"),
        };
        var refresh = $"fake-rt-{KeyValue}-{Guid.NewGuid():N}";
        return Task.FromResult(new OAuthGrant(refresh, AccessToken(), DateTime.UtcNow.AddHours(1), scopes,
            $"organizator.{KeyValue}@example.com", Subject));
    }

    public Task<AccessGrant> RefreshAsync(string refreshToken, CancellationToken cancellationToken) =>
        store.IsRevoked(refreshToken) || !refreshToken.StartsWith("fake-rt-", StringComparison.Ordinal)
            ? throw new StorageException(StorageErrorKind.TokenInvalid, "Fake: refresh token revoked")
            : Task.FromResult(new AccessGrant(AccessToken(), DateTime.UtcNow.AddHours(1)));

    public Task RevokeAsync(string refreshToken, CancellationToken cancellationToken)
    {
        store.Revoke(refreshToken);
        return Task.CompletedTask;
    }

    public bool ScopesAreMinimal(IReadOnlyCollection<string> grantedScopes) => ScopeRules.AreMinimal(grantedScopes);

    public Task<StorageFolder> EnsureEventFolderAsync(string accessToken, string? folderId, string name, CancellationToken cancellationToken)
    {
        Check(accessToken);
        return Task.FromResult(folderId is null ? store.CreateFolder(Root, name) : store.GetFolder(Root, folderId));
    }

    public Task<IReadOnlyList<StorageFolder>> ListOwnFoldersAsync(string accessToken, CancellationToken cancellationToken)
    {
        Check(accessToken);
        return Task.FromResult(store.ListFolders(Root));
    }

    public Task<StorageQuota> GetQuotaAsync(string accessToken, CancellationToken cancellationToken)
    {
        Check(accessToken);
        const long limit = 15L * 1024 * 1024 * 1024;
        return Task.FromResult(new StorageQuota(store.UsedBytes(Root), limit));
    }

    public Task<string> WriteFileAsync(string accessToken, string folderId, string name, string mimeType, byte[] content,
        CancellationToken cancellationToken)
    {
        Check(accessToken);
        FailIfMarked(folderId);
        return Task.FromResult(store.WriteFile(Root, folderId, name, content));
    }

    public Task<UploadTarget> BeginUploadAsync(string accessToken, UploadSpec spec, CancellationToken cancellationToken)
    {
        Check(accessToken);
        FailIfMarked(spec.FolderId);
        var session = store.BeginSession(Root, spec, blocked: store.FolderName(Root, spec.FolderId).Contains("[blocked]"));
        var proxy = spec.ForceProxy || PreferredMode == UploadMode.Proxy;
        var limits = configuration.Limits;
        return Task.FromResult(proxy
            ? new UploadTarget(UploadMode.Proxy, null, null, new Dictionary<string, string>(), limits.ProxyChunkSize, session)
            : new UploadTarget(UploadMode.Direct, $"/PhotoDrop/dev/fake-storage/{session}", "PUT", new Dictionary<string, string>(),
                limits.DirectChunkSize, session));
    }

    public async Task<ChunkResult> UploadChunkAsync(string accessToken, string providerState, long offset, long totalSize, Stream chunk,
        long chunkLength, CancellationToken cancellationToken)
    {
        Check(accessToken);
        return await store.ReceiveAsync(providerState, offset, chunkLength, totalSize, chunk, cancellationToken);
    }

    public Task<long> GetReceivedBytesAsync(string accessToken, string providerState, CancellationToken cancellationToken)
    {
        Check(accessToken);
        return Task.FromResult(store.Received(providerState));
    }

    public Task<StoredFile?> FindUploadAsync(string accessToken, UploadSpec spec, string? providerState, CancellationToken cancellationToken)
    {
        Check(accessToken);
        return Task.FromResult(store.FindFile(Root, spec.FolderId, spec.FileName, spec.MimeType));
    }

    public Task DeleteAsync(string accessToken, string fileId, CancellationToken cancellationToken)
    {
        Check(accessToken);
        store.DeleteFile(Root, fileId);
        return Task.CompletedTask;
    }

    public Task<StorageContent?> GetThumbnailAsync(string accessToken, string fileId, CancellationToken cancellationToken)
    {
        Check(accessToken);
        return Task.FromResult(store.Open(Root, fileId, imagesOnly: true));
    }

    /// <summary>The simulator has no sizes: the preview is the same image as the thumbnail.</summary>
    public Task<StorageContent?> GetPreviewAsync(string accessToken, string fileId, CancellationToken cancellationToken) =>
        GetThumbnailAsync(accessToken, fileId, cancellationToken);

    public Task<StorageContent?> DownloadAsync(string accessToken, string fileId, CancellationToken cancellationToken)
    {
        Check(accessToken);
        return Task.FromResult(store.Open(Root, fileId, imagesOnly: false));
    }

    private string Root => Path.Combine(KeyValue, Subject);

    private string AccessToken() => $"fake-at-{KeyValue}";

    private void Check(string accessToken)
    {
        if (accessToken != AccessToken())
        {
            throw new StorageException(StorageErrorKind.TokenInvalid, "Fake: wrong access token");
        }
    }

    private void FailIfMarked(string folderId)
    {
        var name = store.FolderName(Root, folderId);
        if (name.Contains("[full]", StringComparison.Ordinal))
        {
            throw new StorageException(StorageErrorKind.StorageFull, "Fake: storage full");
        }

        if (name.Contains("[nowrite]", StringComparison.Ordinal))
        {
            throw new StorageException(StorageErrorKind.Failed, "Fake: write failed");
        }
    }
}

/// <summary>Files of the fake clouds on disk (one per process, shared by the three fake providers and the dev endpoints).</summary>
internal sealed class FakeStorageStore
{
    private readonly string _root;
    private readonly ConcurrentDictionary<string, byte> _revoked = new();
    private readonly object _gate = new();

    public FakeStorageStore(PhotoDropConfiguration configuration)
    {
        _root = string.IsNullOrWhiteSpace(configuration.FakeStorageDirectory)
            ? Path.Combine(Path.GetTempPath(), "fr-tech-photodrop-fake")
            : configuration.FakeStorageDirectory;
        Directory.CreateDirectory(Path.Combine(_root, "sessions"));
    }

    public string RootDirectory => _root;

    public bool IsRevoked(string refreshToken) => _revoked.ContainsKey(refreshToken);

    public void Revoke(string refreshToken) => _revoked[refreshToken] = 0;

    public StorageFolder CreateFolder(string account, string name)
    {
        var id = Guid.NewGuid().ToString("N");
        var directory = FolderPath(account, id);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, ".name"), name);
        return new StorageFolder(id, name, null, DateTime.UtcNow);
    }

    public StorageFolder GetFolder(string account, string folderId)
    {
        var directory = FolderPath(account, folderId);
        return Directory.Exists(directory)
            ? new StorageFolder(folderId, FolderName(account, folderId), null, Directory.GetCreationTimeUtc(directory))
            : throw new StorageException(StorageErrorKind.NotFound, "Fake: folder not found");
    }

    public IReadOnlyList<StorageFolder> ListFolders(string account)
    {
        var directory = Path.Combine(_root, account);
        return Directory.Exists(directory)
            ? Directory.GetDirectories(directory).Select(d => GetFolder(account, Path.GetFileName(d))).OrderByDescending(f => f.CreatedAt).ToList()
            : [];
    }

    public string FolderName(string account, string folderId)
    {
        var file = Path.Combine(FolderPath(account, folderId), ".name");
        return File.Exists(file) ? File.ReadAllText(file) : string.Empty;
    }

    public long UsedBytes(string account)
    {
        var directory = Path.Combine(_root, account);
        return Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length)
            : 0;
    }

    public string WriteFile(string account, string folderId, string name, byte[] content)
    {
        File.WriteAllBytes(FilePath(account, folderId, name), content);
        return $"{folderId}/{name}";
    }

    public string BeginSession(string account, UploadSpec spec, bool blocked)
    {
        _ = FilePath(account, spec.FolderId, spec.FileName);
        var id = Guid.NewGuid().ToString("N");
        var session = new Session(account, spec.FolderId, spec.FileName, spec.Size, blocked);
        File.WriteAllText(SessionPath(id, ".json"), JsonSerializer.Serialize(session));
        File.WriteAllBytes(SessionPath(id, ".part"), []);
        return id;
    }

    public bool IsBlocked(string sessionId) => ReadSession(sessionId)?.Blocked ?? false;

    public bool SessionExists(string sessionId) => ReadSession(sessionId) is not null;

    public long Received(string sessionId)
    {
        var session = ReadSession(sessionId) ?? throw new StorageException(StorageErrorKind.NotFound, "Fake: session not found");
        var part = SessionPath(sessionId, ".part");
        return File.Exists(part) ? new FileInfo(part).Length : session.Size;
    }

    /// <summary>Appends a chunk at <paramref name="offset"/> (must equal the received bytes); moves the file to its folder when complete.</summary>
    public async Task<ChunkResult> ReceiveAsync(string sessionId, long offset, long length, long totalSize, Stream chunk,
        CancellationToken cancellationToken)
    {
        var session = ReadSession(sessionId) ?? throw new StorageException(StorageErrorKind.NotFound, "Fake: session not found");
        var part = SessionPath(sessionId, ".part");
        if (!File.Exists(part))
        {
            return new ChunkResult(session.Size, true);
        }

        if (totalSize != session.Size || offset != new FileInfo(part).Length || offset + length > session.Size)
        {
            throw new StorageException(StorageErrorKind.Failed, "Fake: wrong chunk range");
        }

        await using (var output = new FileStream(part, FileMode.Append, FileAccess.Write))
        {
            var buffer = new byte[81920];
            long left = length;
            while (left > 0)
            {
                var read = await chunk.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                left -= read;
            }
        }

        var received = new FileInfo(part).Length;
        if (received < session.Size)
        {
            return new ChunkResult(received, false);
        }

        lock (_gate)
        {
            File.Move(part, FilePath(session.Account, session.FolderId, session.FileName), overwrite: true);
        }

        return new ChunkResult(received, true);
    }

    public StoredFile? FindFile(string account, string folderId, string name, string declaredMime)
    {
        var path = FilePath(account, folderId, name);
        if (!File.Exists(path))
        {
            return null;
        }

        // Like a cloud that sniffs content: a file whose bytes do not fit the declared type is reported as binary.
        var head = new byte[16];
        int read;
        using (var stream = File.OpenRead(path))
        {
            read = stream.Read(head);
        }

        var mime = declaredMime.StartsWith("image/", StringComparison.Ordinal) || declaredMime.StartsWith("video/", StringComparison.Ordinal)
            ? FileSignatures.Matches(declaredMime, head.AsSpan(0, read)) ? declaredMime : "application/octet-stream"
            : declaredMime;
        return new StoredFile($"{folderId}/{name}", new FileInfo(path).Length, mime, folderId, null);
    }

    public void DeleteFile(string account, string fileId)
    {
        var path = FileIdPath(account, fileId);
        if (!File.Exists(path))
        {
            throw new StorageException(StorageErrorKind.NotFound, "Fake: file not found");
        }

        File.Delete(path);
    }

    public StorageContent? Open(string account, string fileId, bool imagesOnly)
    {
        var path = FileIdPath(account, fileId);
        var mime = ProviderHttp.MimeFromName(path);
        if (!File.Exists(path) || (imagesOnly && mime is not ("image/jpeg" or "image/png" or "image/webp")))
        {
            return null;
        }

        return new StorageContent(File.OpenRead(path), mime);
    }

    private Session? ReadSession(string sessionId)
    {
        if (sessionId.Length != 32 || !sessionId.All(Uri.IsHexDigit))
        {
            return null;
        }

        var file = SessionPath(sessionId, ".json");
        return File.Exists(file) ? JsonSerializer.Deserialize<Session>(File.ReadAllText(file)) : null;
    }

    private string SessionPath(string sessionId, string extension) => Path.Combine(_root, "sessions", sessionId + extension);

    private string FolderPath(string account, string folderId) =>
        folderId.Length == 32 && folderId.All(Uri.IsHexDigit)
            ? Path.Combine(_root, account, folderId)
            : throw new StorageException(StorageErrorKind.NotFound, "Fake: bad folder id");

    private string FilePath(string account, string folderId, string name)
    {
        if (name.Length == 0 || Path.GetFileName(name) != name || name.StartsWith('.'))
        {
            throw new StorageException(StorageErrorKind.Failed, "Fake: bad file name");
        }

        var directory = FolderPath(account, folderId);
        return Directory.Exists(directory)
            ? Path.Combine(directory, name)
            : throw new StorageException(StorageErrorKind.NotFound, "Fake: folder not found");
    }

    private string FileIdPath(string account, string fileId)
    {
        var slash = fileId.IndexOf('/');
        return slash > 0 ? FilePath(account, fileId[..slash], fileId[(slash + 1)..]) : throw new StorageException(StorageErrorKind.NotFound, "Fake: bad file id");
    }

    private sealed record Session(string Account, string FolderId, string FileName, long Size, bool Blocked);
}
