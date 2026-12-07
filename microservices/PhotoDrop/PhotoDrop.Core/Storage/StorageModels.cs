namespace PhotoDrop.Core.Storage;

/// <summary>Result of the OAuth code exchange.</summary>
public sealed record OAuthGrant(
    string RefreshToken,
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    IReadOnlyCollection<string> GrantedScopes,
    string AccountEmail,
    string AccountSubject);

public sealed record AccessGrant(string AccessToken, DateTime ExpiresAt, string? NewRefreshToken = null);

/// <summary>A folder created by FR-TECH. <see cref="WebUrl"/> opens it in the cloud's web UI.</summary>
public sealed record StorageFolder(string Id, string Name, string? WebUrl, DateTime? CreatedAt = null);

/// <summary>Space of the account; <see cref="LimitBytes"/> null = unlimited.</summary>
public sealed record StorageQuota(long UsedBytes, long? LimitBytes)
{
    public long? FreeBytes => LimitBytes is { } limit ? Math.Max(0, limit - UsedBytes) : null;
}

/// <summary>What is being uploaded and where. <see cref="Marker"/> (the upload id) lets the server find the file afterwards.</summary>
public sealed record UploadSpec(string FolderId, string FileName, string MimeType, long Size, string Marker, string Origin,
    bool ForceProxy = false);

/// <summary>
/// Where the browser sends the bytes. Direct: <see cref="Url"/> (session URL, secret, not stored) with
/// <see cref="Method"/> and <see cref="Headers"/>; Proxy: chunks to PhotoDrop. <see cref="ProviderState"/> is kept by the
/// server (encrypted in the cache) to resume or verify; it may itself be secret.
/// </summary>
public sealed record UploadTarget(
    Enums.UploadMode Mode,
    string? Url,
    string? Method,
    IReadOnlyDictionary<string, string> Headers,
    int ChunkSize,
    string? ProviderState);

public sealed record ChunkResult(long ReceivedBytes, bool Completed);

/// <summary>A file as the cloud reports it after the upload.</summary>
public sealed record StoredFile(string Id, long Size, string MimeType, string? ParentId, string? WebViewLink);

/// <summary>A stream from the cloud with its content type; the caller disposes it.</summary>
public sealed record StorageContent(Stream Content, string ContentType) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}
