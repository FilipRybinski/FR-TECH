using PhotoDrop.Core.Enums;

namespace PhotoDrop.Core.Storage;

/// <summary>
/// One cloud (§ 4.3): OAuth with PKCE, the event folder, uploads and their verification. Implementations live in
/// Infrastructure (<c>GoogleDriveProvider</c> and <c>FakeStorageProvider</c>).
/// Every call that touches files takes a short-lived access token; refresh tokens never leave the
/// <see cref="IStorageProvider"/> and the encrypted column. Failures are <see cref="StorageException"/>.
/// </summary>
public interface IStorageProvider
{
    StorageProviderKey Key { get; }

    /// <summary>Preferred upload mode for photos.</summary>
    UploadMode PreferredMode { get; }

    /// <summary>
    /// Whether <see cref="RevokeAsync"/> ends the whole grant of the account (Google), not only this token: then it may be called
    /// only when no other active event of the owner uses the same account (§ 4.3a).
    /// </summary>
    bool RevokeEndsWholeGrant { get; }

    /// <summary>Whether the cloud has a revoke endpoint.</summary>
    bool CanRevoke { get; }

    /// <summary>Consent page URL with the minimal scope, offline access, <paramref name="state"/> and the S256 PKCE challenge.</summary>
    string BuildAuthorizationUrl(string state, string codeChallenge, string redirectUri);

    /// <summary>Exchanges the authorization code; the result carries the granted scopes to check.</summary>
    Task<OAuthGrant> ExchangeCodeAsync(string code, string codeVerifier, string redirectUri, CancellationToken cancellationToken);

    /// <summary>New access token from a refresh token. <see cref="StorageErrorKind.TokenInvalid"/> when revoked.</summary>
    Task<AccessGrant> RefreshAsync(string refreshToken, CancellationToken cancellationToken);

    Task RevokeAsync(string refreshToken, CancellationToken cancellationToken);

    /// <summary>Whether <paramref name="grantedScopes"/> are exactly the scopes FR-TECH asks for (nothing broader).</summary>
    bool ScopesAreMinimal(IReadOnlyCollection<string> grantedScopes);

    /// <summary>Finds the folder by id (when it was created by FR-TECH) or creates <paramref name="name"/> in the FR-TECH area.</summary>
    Task<StorageFolder> EnsureEventFolderAsync(string accessToken, string? folderId, string name, CancellationToken cancellationToken);

    /// <summary>Event folders created earlier by FR-TECH.</summary>
    Task<IReadOnlyList<StorageFolder>> ListOwnFoldersAsync(string accessToken, CancellationToken cancellationToken);

    Task<StorageQuota> GetQuotaAsync(string accessToken, CancellationToken cancellationToken);

    /// <summary>Writes a small file from the server (test file, cover); returns its id.</summary>
    Task<string> WriteFileAsync(string accessToken, string folderId, string name, string mimeType, byte[] content,
        CancellationToken cancellationToken);

    /// <summary>Starts an upload of one file in the event folder. The direct URL goes to the browser only, never to logs or the database.</summary>
    Task<UploadTarget> BeginUploadAsync(string accessToken, UploadSpec spec, CancellationToken cancellationToken);

    /// <summary>Variant B: streams one chunk of the request body to the cloud without buffering the file.</summary>
    Task<ChunkResult> UploadChunkAsync(string accessToken, string providerState, long offset, long totalSize, Stream chunk,
        long chunkLength, CancellationToken cancellationToken);

    /// <summary>Variant B: how many bytes the cloud has, for resuming.</summary>
    Task<long> GetReceivedBytesAsync(string accessToken, string providerState, CancellationToken cancellationToken);

    /// <summary>The finished file of an upload (found by the marker, never by an id from the client); null when not finished.</summary>
    Task<StoredFile?> FindUploadAsync(string accessToken, UploadSpec spec, string? providerState, CancellationToken cancellationToken);

    Task DeleteAsync(string accessToken, string fileId, CancellationToken cancellationToken);

    /// <summary>Thumbnail streamed from the cloud; null when the cloud has none.</summary>
    Task<StorageContent?> GetThumbnailAsync(string accessToken, string fileId, CancellationToken cancellationToken);

    /// <summary>Larger preview (never the original) for the owner's viewer; falls back to the thumbnail when the cloud has no size to pick. Null when there is none.</summary>
    Task<StorageContent?> GetPreviewAsync(string accessToken, string fileId, CancellationToken cancellationToken);

    /// <summary>Content of a small file (the cover); null when it is gone.</summary>
    Task<StorageContent?> DownloadAsync(string accessToken, string fileId, CancellationToken cancellationToken);
}
