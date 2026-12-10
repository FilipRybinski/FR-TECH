using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Core.Enums;

namespace PhotoDrop.Application.Services;

/// <summary>OAuth state kept for 10 minutes, bound to the user who started it, usable once (§ 4.3, § 6.2 CSRF).</summary>
public sealed record OAuthState(Guid UserId, StorageProviderKey Provider, string CodeVerifier, string ReturnTo, Guid? EventId);

public sealed class OAuthFlow(IPhotoDropCache cache)
{
    public const string DefaultReturnTo = "/app/photo-drop/new?step=2";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Only paths of the module: no other host, no protocol-relative <c>//</c> or <c>/\</c> tricks.</summary>
    public static bool IsAllowedReturnTo(string? returnTo) =>
        returnTo is not null && returnTo.StartsWith("/app/photo-drop", StringComparison.Ordinal)
                             && !returnTo.Contains("//", StringComparison.Ordinal) && !returnTo.Contains('\\')
                             && !returnTo.Any(char.IsControl);

    /// <summary>Stores a new state and returns it with the PKCE S256 challenge.</summary>
    public async Task<(string State, string CodeChallenge)> BeginAsync(Guid userId, StorageProviderKey provider, string returnTo,
        Guid? eventId, CancellationToken cancellationToken)
    {
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        await cache.SetAsync(CacheKeys.OAuthState(state),
            JsonSerializer.Serialize(new OAuthState(userId, provider, verifier, returnTo, eventId), Json), Lifetime, cancellationToken);
        return (state, challenge);
    }

    /// <summary>The state once; null when unknown, expired or already used.</summary>
    public async Task<OAuthState?> TakeAsync(string? state, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(state) || state.Length > 100)
        {
            return null;
        }

        var raw = await cache.TakeAsync(CacheKeys.OAuthState(state), cancellationToken);
        return raw is null ? null : JsonSerializer.Deserialize<OAuthState>(raw, Json);
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
