using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PhotoDrop.Core.Storage;

namespace PhotoDrop.Infrastructure.Storage;

/// <summary>
/// HTTP helpers of the real providers. Errors carry only the provider name and the status: never a token, a session URL
/// or a response body, because exception messages end up in logs.
/// </summary>
internal static class ProviderHttp
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static HttpRequestMessage Bearer(HttpMethod method, string url, string accessToken, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    public static StringContent JsonBody(object body) => new(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");

    /// <summary>Sends and returns a successful response, or throws a <see cref="StorageException"/> classified by the provider.</summary>
    public static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpRequestMessage request, string provider,
        Func<HttpStatusCode, string, StorageErrorKind> classify, CancellationToken cancellationToken,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead, params HttpStatusCode[] alsoOk)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, completion, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new StorageException(StorageErrorKind.Failed, $"{provider}: network error", exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new StorageException(StorageErrorKind.Failed, $"{provider}: timeout", exception);
        }

        if (response.IsSuccessStatusCode || alsoOk.Contains(response.StatusCode))
        {
            return response;
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var kind = classify(response.StatusCode, body);
            throw new StorageException(kind, $"{provider} returned {(int)response.StatusCode} ({kind})");
        }
    }

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        using (response)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return document.RootElement.Clone();
        }
    }

    public static string? String(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static long? Long(this JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetInt64(),
            JsonValueKind.String when long.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null,
        };
    }

    public static JsonElement? Object(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    /// <summary>Claims of an ID token received straight from the token endpoint over TLS (no signature check needed there).</summary>
    public static JsonElement IdTokenClaims(string? idToken)
    {
        var parts = idToken?.Split('.');
        if (parts is not { Length: 3 })
        {
            return default;
        }

        var payload = parts[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
        return document.RootElement.Clone();
    }

    /// <summary>OAuth token endpoint error: a dead grant is <see cref="StorageErrorKind.TokenInvalid"/>, missing consent its own kind.</summary>
    public static StorageErrorKind ClassifyTokenError(HttpStatusCode status, string body)
    {
        if (body.Contains("consent_required", StringComparison.Ordinal) || body.Contains("AADSTS65001", StringComparison.Ordinal)
                                                                      || body.Contains("AADSTS90094", StringComparison.Ordinal))
        {
            return StorageErrorKind.AdminConsentRequired;
        }

        if (body.Contains("admin_policy_enforced", StringComparison.Ordinal) || body.Contains("AADSTS53003", StringComparison.Ordinal))
        {
            return StorageErrorKind.AdminPolicy;
        }

        return status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized ? StorageErrorKind.TokenInvalid : StorageErrorKind.Failed;
    }

    public static async Task<JsonElement> PostFormAsync(HttpClient http, string url, IEnumerable<KeyValuePair<string, string>> form,
        string provider, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) };
        return await ReadJsonAsync(await SendAsync(http, request, provider, ClassifyTokenError, cancellationToken), cancellationToken);
    }

    public static IReadOnlyCollection<string> SplitScopes(string? scopes) =>
        (scopes ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Granted scopes are minimal when the required one is there and nothing outside the allowed set (case-insensitive).</summary>
    public static bool ScopesWithin(IReadOnlyCollection<string> granted, string required, IReadOnlyCollection<string> allowed) =>
        granted.Contains(required, StringComparer.OrdinalIgnoreCase) && granted.All(s => allowed.Contains(s, StringComparer.OrdinalIgnoreCase));

    /// <summary>Received bytes from a resumable upload <c>Range: bytes=0-N</c> header (none = 0).</summary>
    public static long ReceivedFromRange(HttpResponseMessage response)
    {
        var range = response.Headers.TryGetValues("Range", out var values) ? values.FirstOrDefault() : null;
        var dash = range?.LastIndexOf('-') ?? -1;
        return dash > 0 && long.TryParse(range![(dash + 1)..], out var last) ? last + 1 : 0;
    }

    public static string MimeFromName(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".heic" => "image/heic",
        ".heif" => "image/heif",
        ".webp" => "image/webp",
        ".mp4" => "video/mp4",
        ".mov" => "video/quicktime",
        ".txt" => "text/plain",
        _ => "application/octet-stream",
    };
}
