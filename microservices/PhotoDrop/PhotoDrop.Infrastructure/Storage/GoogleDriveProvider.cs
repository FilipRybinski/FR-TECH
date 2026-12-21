using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Storage;
using static PhotoDrop.Infrastructure.Storage.ProviderHttp;

namespace PhotoDrop.Infrastructure.Storage;

/// <summary>
/// Google Drive v3 with <c>drive.file</c>: the app sees only files and folders it created. Guests upload straight to
/// Google through a resumable session started by the server with the app's <c>Origin</c> (variant A, decision D1).
/// Revoking a token ends the whole grant of the account, hence the revoke rule (§ 6.1).
/// </summary>
internal sealed partial class GoogleDriveProvider(HttpClient http, ProviderConfiguration settings, LimitsConfiguration limits, TimeProvider clock)
    : IStorageProvider
{
    private const string Name = "Google Drive";
    private const string Api = "https://www.googleapis.com/drive/v3";
    private const string UploadApi = "https://www.googleapis.com/upload/drive/v3";
    private const string FolderMime = "application/vnd.google-apps.folder";
    private const string RootFolderName = "FR-TECH Zbiórki zdjęć";
    private const string MarkerProperty = "frtechUpload";
    private const string FileFields = "id,name,size,mimeType,parents,webViewLink,trashed";

    public StorageProviderKey Key => StorageProviderKey.Google;
    public UploadMode PreferredMode => UploadMode.Direct;
    public bool RevokeEndsWholeGrant => true;
    public bool CanRevoke => true;

    public string BuildAuthorizationUrl(string state, string codeChallenge, string redirectUri) =>
        "https://accounts.google.com/o/oauth2/v2/auth?response_type=code&access_type=offline&prompt=consent" +
        "&include_granted_scopes=false" +
        $"&client_id={Uri.EscapeDataString(settings.ClientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
        $"&scope={Uri.EscapeDataString(string.Join(' ', ScopeRules.GoogleRequested))}" +
        $"&state={Uri.EscapeDataString(state)}&code_challenge={Uri.EscapeDataString(codeChallenge)}&code_challenge_method=S256";

    public async Task<OAuthGrant> ExchangeCodeAsync(string code, string codeVerifier, string redirectUri, CancellationToken cancellationToken)
    {
        var token = await PostFormAsync(http, "https://oauth2.googleapis.com/token",
        [
            new("grant_type", "authorization_code"), new("code", code), new("code_verifier", codeVerifier),
            new("client_id", settings.ClientId), new("client_secret", settings.ClientSecret), new("redirect_uri", redirectUri),
        ], Name, cancellationToken);
        var claims = IdTokenClaims(token.String("id_token"));
        return new OAuthGrant(
            token.String("refresh_token") ?? throw new StorageException(StorageErrorKind.TokenInvalid, $"{Name}: no refresh token"),
            token.String("access_token") ?? string.Empty,
            clock.GetUtcNow().UtcDateTime.AddSeconds(token.Long("expires_in") ?? 3600),
            SplitScopes(token.String("scope")),
            claims.String("email") ?? string.Empty,
            claims.String("sub") ?? string.Empty);
    }

    public async Task<AccessGrant> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var token = await PostFormAsync(http, "https://oauth2.googleapis.com/token",
        [
            new("grant_type", "refresh_token"), new("refresh_token", refreshToken),
            new("client_id", settings.ClientId), new("client_secret", settings.ClientSecret),
        ], Name, cancellationToken);
        return new AccessGrant(token.String("access_token") ?? string.Empty,
            clock.GetUtcNow().UtcDateTime.AddSeconds(token.Long("expires_in") ?? 3600),
            token.String("refresh_token"));
    }

    public async Task RevokeAsync(string refreshToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/revoke")
        {
            Content = new FormUrlEncodedContent([new("token", refreshToken)]),
        };
        (await SendAsync(http, request, Name, ClassifyTokenError, cancellationToken)).Dispose();
    }

    public bool ScopesAreMinimal(IReadOnlyCollection<string> grantedScopes) => ScopeRules.AreMinimal(grantedScopes);

    public async Task<StorageFolder> EnsureEventFolderAsync(string accessToken, string? folderId, string name,
        CancellationToken cancellationToken)
    {
        if (folderId is not null)
        {
            var existing = await GetAsync(accessToken, $"{Api}/files/{Uri.EscapeDataString(folderId)}?fields=id,name,webViewLink,trashed,createdTime",
                cancellationToken);
            return existing.ValueKind == JsonValueKind.Object && existing.TryGetProperty("trashed", out var trashed) && trashed.GetBoolean()
                ? throw new StorageException(StorageErrorKind.NotFound, $"{Name}: folder in trash")
                : Folder(existing);
        }

        var root = await FindOrCreateRootAsync(accessToken, cancellationToken);
        return Folder(await CreateFolderAsync(accessToken, name, root, cancellationToken));
    }

    public async Task<IReadOnlyList<StorageFolder>> ListOwnFoldersAsync(string accessToken, CancellationToken cancellationToken)
    {
        var q = Uri.EscapeDataString($"mimeType='{FolderMime}' and trashed=false and name!='{RootFolderName}'");
        var list = await GetAsync(accessToken,
            $"{Api}/files?q={q}&orderBy=createdTime desc&pageSize=100&fields=files(id,name,webViewLink,createdTime)", cancellationToken);
        return list.TryGetProperty("files", out var files) ? files.EnumerateArray().Select(Folder).ToList() : [];
    }

    public async Task<StorageQuota> GetQuotaAsync(string accessToken, CancellationToken cancellationToken)
    {
        var about = await GetAsync(accessToken, $"{Api}/about?fields=storageQuota", cancellationToken);
        var quota = about.Object("storageQuota");
        return new StorageQuota(quota?.Long("usage") ?? 0, quota?.Long("limit"));
    }

    public async Task<string> WriteFileAsync(string accessToken, string folderId, string name, string mimeType, byte[] content,
        CancellationToken cancellationToken)
    {
        var multipart = new MultipartContent("related")
        {
            JsonBody(new { name, parents = new[] { folderId } }),
            new ByteArrayContent(content) { Headers = { ContentType = new MediaTypeHeaderValue(mimeType) } },
        };
        using var request = Bearer(HttpMethod.Post, $"{UploadApi}/files?uploadType=multipart&fields=id", accessToken, multipart);
        var file = await ReadJsonAsync(await SendAsync(http, request, Name, Classify, cancellationToken), cancellationToken);
        return file.String("id") ?? throw new StorageException(StorageErrorKind.Failed, $"{Name}: no file id");
    }

    public async Task<UploadTarget> BeginUploadAsync(string accessToken, UploadSpec spec, CancellationToken cancellationToken)
    {
        var metadata = new
        {
            name = spec.FileName,
            parents = new[] { spec.FolderId },
            mimeType = spec.MimeType,
            appProperties = new Dictionary<string, string> { [MarkerProperty] = spec.Marker },
        };
        using var request = Bearer(HttpMethod.Post, $"{UploadApi}/files?uploadType=resumable&fields={FileFields}", accessToken,
            JsonBody(metadata));
        request.Headers.Add("X-Upload-Content-Type", spec.MimeType);
        request.Headers.Add("X-Upload-Content-Length", spec.Size.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!spec.ForceProxy && !string.IsNullOrEmpty(spec.Origin))
        {
            // The session then accepts the browser's PUTs from the app's origin (CORS).
            request.Headers.TryAddWithoutValidation("Origin", spec.Origin);
        }

        using var response = await SendAsync(http, request, Name, Classify, cancellationToken);
        var session = response.Headers.Location?.ToString() ?? throw new StorageException(StorageErrorKind.Failed, $"{Name}: no session");
        return spec.ForceProxy
            ? new UploadTarget(UploadMode.Proxy, null, null, new Dictionary<string, string>(), limits.ProxyChunkSize, session)
            : new UploadTarget(UploadMode.Direct, session, "PUT", new Dictionary<string, string>(), limits.DirectChunkSize, session);
    }

    public async Task<ChunkResult> UploadChunkAsync(string accessToken, string providerState, long offset, long totalSize, Stream chunk,
        long chunkLength, CancellationToken cancellationToken)
    {
        var content = new StreamContent(chunk);
        content.Headers.ContentLength = chunkLength;
        content.Headers.ContentRange = new ContentRangeHeaderValue(offset, offset + chunkLength - 1, totalSize);
        using var request = new HttpRequestMessage(HttpMethod.Put, providerState) { Content = content };
        using var response = await SendAsync(http, request, Name, Classify, cancellationToken, alsoOk: (HttpStatusCode)308);
        return response.StatusCode == (HttpStatusCode)308
            ? new ChunkResult(ReceivedFromRange(response), false)
            : new ChunkResult(totalSize, true);
    }

    public async Task<long> GetReceivedBytesAsync(string accessToken, string providerState, CancellationToken cancellationToken)
    {
        var content = new ByteArrayContent([]);
        content.Headers.TryAddWithoutValidation("Content-Range", "bytes */*");
        using var request = new HttpRequestMessage(HttpMethod.Put, providerState) { Content = content };
        using var response = await SendAsync(http, request, Name, Classify, cancellationToken, alsoOk: (HttpStatusCode)308);
        return response.StatusCode == (HttpStatusCode)308 ? ReceivedFromRange(response) : long.MaxValue;
    }

    public async Task<StoredFile?> FindUploadAsync(string accessToken, UploadSpec spec, string? providerState,
        CancellationToken cancellationToken)
    {
        // By the marker in appProperties set when the session started: never by a file id coming from the client.
        var q = Uri.EscapeDataString(
            $"appProperties has {{ key='{MarkerProperty}' and value='{QueryValue(spec.Marker)}' }} and '{QueryValue(spec.FolderId)}' in parents and trashed=false");
        var list = await GetAsync(accessToken, $"{Api}/files?q={q}&fields=files({FileFields})", cancellationToken);
        if (!list.TryGetProperty("files", out var files) || files.GetArrayLength() == 0)
        {
            return null;
        }

        var file = files[0];
        var parents = file.TryGetProperty("parents", out var p) ? p.EnumerateArray().Select(x => x.GetString()).ToList() : [];
        return new StoredFile(file.String("id") ?? string.Empty, file.Long("size") ?? 0, file.String("mimeType") ?? string.Empty,
            parents.Contains(spec.FolderId) ? spec.FolderId : parents.FirstOrDefault(), file.String("webViewLink"));
    }

    public async Task DeleteAsync(string accessToken, string fileId, CancellationToken cancellationToken)
    {
        using var request = Bearer(HttpMethod.Delete, $"{Api}/files/{Uri.EscapeDataString(fileId)}", accessToken);
        (await SendAsync(http, request, Name, Classify, cancellationToken)).Dispose();
    }

    public Task<StorageContent?> GetThumbnailAsync(string accessToken, string fileId, CancellationToken cancellationToken) =>
        ThumbnailAsync(accessToken, fileId, null, cancellationToken);

    public Task<StorageContent?> GetPreviewAsync(string accessToken, string fileId, CancellationToken cancellationToken) =>
        ThumbnailAsync(accessToken, fileId, PreviewSize, cancellationToken);

    private const int PreviewSize = 1600;

    private async Task<StorageContent?> ThumbnailAsync(string accessToken, string fileId, int? size, CancellationToken cancellationToken)
    {
        var file = await GetAsync(accessToken, $"{Api}/files/{Uri.EscapeDataString(fileId)}?fields=thumbnailLink", cancellationToken);
        return file.String("thumbnailLink") is { } link
            ? await StreamAsync(accessToken, RequireContentUrl(size is { } s ? WithSize(link, s) : link), cancellationToken)
            : null;
    }

    /// <summary>Replaces the <c>=s220</c> size suffix of a Drive thumbnail link; a link without the suffix stays as it is (the thumbnail).</summary>
    internal static string WithSize(string link, int size) => SizeSuffix().Replace(link, $"=s{size}");

    [System.Text.RegularExpressions.GeneratedRegex(@"=s\d+$")]
    private static partial System.Text.RegularExpressions.Regex SizeSuffix();

    public Task<StorageContent?> DownloadAsync(string accessToken, string fileId, CancellationToken cancellationToken) =>
        StreamAsync(accessToken, $"{Api}/files/{Uri.EscapeDataString(fileId)}?alt=media", cancellationToken);

    private const int MaxRedirects = 3;

    /// <summary>
    /// Streams a file with the Bearer token. The client does not follow redirects by itself: every hop is checked against
    /// <see cref="IsContentUrl"/> before the token goes there, so a link or a redirect cannot lead the token to another host.
    /// </summary>
    private async Task<StorageContent?> StreamAsync(string accessToken, string url, CancellationToken cancellationToken)
    {
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            var request = Bearer(HttpMethod.Get, url, accessToken);
            var response = await SendAsync(http, request, Name, Classify, cancellationToken, HttpCompletionOption.ResponseHeadersRead,
                HttpStatusCode.Moved, HttpStatusCode.Found, HttpStatusCode.SeeOther, HttpStatusCode.TemporaryRedirect,
                HttpStatusCode.PermanentRedirect);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                var next = response.Headers.Location is { } location
                    ? new Uri(new Uri(url), location).AbsoluteUri
                    : null;
                response.Dispose();
                url = next is not null && IsContentUrl(next)
                    ? next
                    : throw new StorageException(StorageErrorKind.NotFound, $"{Name}: redirect to a foreign host");
                continue;
            }

            return new StorageContent(new ResponseStream(response, await response.Content.ReadAsStreamAsync(cancellationToken)),
                response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream");
        }

        throw new StorageException(StorageErrorKind.Failed, $"{Name}: too many redirects");
    }

    /// <summary>Hosts the Bearer token may be sent to besides the Drive API: https on <c>*.googleusercontent.com</c> (default port, no credentials in the URL).</summary>
    internal static bool IsContentUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri is { Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0 }
        && uri.Host.EndsWith(".googleusercontent.com", StringComparison.OrdinalIgnoreCase);

    private static string RequireContentUrl(string url) =>
        IsContentUrl(url) ? url : throw new StorageException(StorageErrorKind.NotFound, $"{Name}: thumbnail link on a foreign host");

    /// <summary>A value inside a quoted Drive query string: backslash and quote escaped, so it cannot end the string.</summary>
    internal static string QueryValue(string value) => value.Replace("\\", "\\\\").Replace("'", "\\'");

    private async Task<string> FindOrCreateRootAsync(string accessToken, CancellationToken cancellationToken)
    {
        var q = Uri.EscapeDataString($"mimeType='{FolderMime}' and name='{RootFolderName}' and 'root' in parents and trashed=false");
        var list = await GetAsync(accessToken, $"{Api}/files?q={q}&fields=files(id)", cancellationToken);
        if (list.TryGetProperty("files", out var files) && files.GetArrayLength() > 0 && files[0].String("id") is { } id)
        {
            return id;
        }

        return (await CreateFolderAsync(accessToken, RootFolderName, null, cancellationToken)).String("id")
               ?? throw new StorageException(StorageErrorKind.Failed, $"{Name}: no folder id");
    }

    private async Task<JsonElement> CreateFolderAsync(string accessToken, string name, string? parent, CancellationToken cancellationToken)
    {
        object body = parent is null ? new { name, mimeType = FolderMime } : new { name, mimeType = FolderMime, parents = new[] { parent } };
        using var request = Bearer(HttpMethod.Post, $"{Api}/files?fields=id,name,webViewLink,createdTime", accessToken, JsonBody(body));
        return await ReadJsonAsync(await SendAsync(http, request, Name, Classify, cancellationToken), cancellationToken);
    }

    private async Task<JsonElement> GetAsync(string accessToken, string url, CancellationToken cancellationToken)
    {
        using var request = Bearer(HttpMethod.Get, url, accessToken);
        return await ReadJsonAsync(await SendAsync(http, request, Name, Classify, cancellationToken), cancellationToken);
    }

    private static StorageFolder Folder(JsonElement e) =>
        new(e.String("id") ?? string.Empty, e.String("name") ?? string.Empty, e.String("webViewLink"),
            DateTime.TryParse(e.String("createdTime"), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var created)
                ? created
                : null);

    /// <summary>Drive error reasons: <c>storageQuotaExceeded</c>, <c>insufficientPermissions</c>, domain policy.</summary>
    private static StorageErrorKind Classify(HttpStatusCode status, string body) => status switch
    {
        HttpStatusCode.Unauthorized => StorageErrorKind.TokenInvalid,
        HttpStatusCode.NotFound => StorageErrorKind.NotFound,
        HttpStatusCode.Forbidden when body.Contains("storageQuotaExceeded", StringComparison.Ordinal)
                                      || body.Contains("quotaExceeded\"", StringComparison.Ordinal) => StorageErrorKind.StorageFull,
        HttpStatusCode.Forbidden when body.Contains("insufficientPermissions", StringComparison.Ordinal)
                                      || body.Contains("ACCESS_TOKEN_SCOPE_INSUFFICIENT", StringComparison.Ordinal) => StorageErrorKind.ScopeMismatch,
        HttpStatusCode.Forbidden when body.Contains("domainPolicy", StringComparison.Ordinal)
                                      || body.Contains("appNotAuthorized", StringComparison.Ordinal) => StorageErrorKind.AdminPolicy,
        _ => StorageErrorKind.Failed,
    };
}

/// <summary>A response body that disposes its response with it.</summary>
internal sealed class ResponseStream(HttpResponseMessage response, Stream inner) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        inner.ReadAsync(buffer, cancellationToken);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
            response.Dispose();
        }

        base.Dispose(disposing);
    }
}
