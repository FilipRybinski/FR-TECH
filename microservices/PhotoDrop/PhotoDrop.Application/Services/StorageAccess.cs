using Microsoft.Extensions.Logging;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Exceptions;
using PhotoDrop.Core.Repositories;
using PhotoDrop.Core.Storage;

namespace PhotoDrop.Application.Services;

/// <summary>
/// Access tokens for a connection: from the cache (encrypted, at most 55 min) or refreshed with the decrypted refresh token.
/// A refresh token rotated by the cloud is stored again encrypted (the caller saves the entity).
/// </summary>
public sealed class StorageAccess(IStorageProviders providers, ITokenProtector protector, IPhotoDropCache cache, TimeProvider timeProvider)
{
    private static readonly TimeSpan MaxCachedLifetime = TimeSpan.FromMinutes(55);
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromMinutes(5);

    /// <summary>The provider of a connection, even when turned off later (an existing event keeps working until closed).</summary>
    public IStorageProvider Provider(StorageProviderKey key) =>
        providers.FindAny(key) ?? throw new ProviderDisabledException();

    public async Task<string> AccessTokenAsync(ICloudCredentials credentials, CancellationToken cancellationToken)
    {
        var cacheKey = CacheKeys.AccessToken(credentials.CredentialsKey);
        var cached = await cache.GetAsync(cacheKey, cancellationToken);
        if (cached is not null && TryUnprotect(cached, out var token))
        {
            return token;
        }

        var encrypted = credentials.EncryptedRefreshToken
                        ?? throw new StorageException(StorageErrorKind.TokenInvalid, "The connection has no refresh token any more");
        var refreshToken = protector.Unprotect(encrypted, credentials.KeyId);
        var grant = await Provider(credentials.Provider).RefreshAsync(refreshToken, cancellationToken);
        if (!string.IsNullOrEmpty(grant.NewRefreshToken) && grant.NewRefreshToken != refreshToken)
        {
            var (ciphertext, keyId) = protector.Protect(grant.NewRefreshToken);
            credentials.RotateRefreshToken(ciphertext, keyId);
        }

        var lifetime = grant.ExpiresAt - timeProvider.GetUtcNow().UtcDateTime - ExpiryMargin;
        if (lifetime > TimeSpan.Zero)
        {
            await cache.SetAsync(cacheKey, Protect(grant.AccessToken), lifetime < MaxCachedLifetime ? lifetime : MaxCachedLifetime,
                cancellationToken);
        }

        return grant.AccessToken;
    }

    public Task ForgetAccessTokenAsync(ICloudCredentials credentials, CancellationToken cancellationToken) =>
        cache.RemoveAsync(CacheKeys.AccessToken(credentials.CredentialsKey), cancellationToken);

    /// <summary>Encrypts a secret for the cache (<c>keyId:base64</c>).</summary>
    public string Protect(string secret)
    {
        var (ciphertext, keyId) = protector.Protect(secret);
        return $"{keyId}:{Convert.ToBase64String(ciphertext)}";
    }

    public bool TryUnprotect(string value, out string secret)
    {
        secret = string.Empty;
        var separator = value.IndexOf(':');
        if (separator <= 0)
        {
            return false;
        }

        try
        {
            secret = protector.Unprotect(Convert.FromBase64String(value[(separator + 1)..]), value[..separator]);
            return true;
        }
        catch (Exception exception) when (exception is FormatException or System.Security.Cryptography.CryptographicException
                                              or KeyNotFoundException)
        {
            return false;
        }
    }
}

/// <summary>
/// Deletes a connection's token and revokes it at the cloud when allowed (§ 4.3a): Google's revoke ends the whole grant of
/// the account, so it is called only when no other token of the owner comes from the same account.
/// Revoking is best effort: the token is forgotten here in any case.
/// </summary>
public sealed class TokenRevoker(
    StorageAccess access,
    ITokenProtector protector,
    IPhotoEventRepository events,
    ILogger<TokenRevoker> logger)
{
    /// <summary>Revokes by the rule; the caller then clears the token (<see cref="EventStorage.ForgetToken"/> or removes the row).</summary>
    /// <param name="allOfOwnerGo">All tokens of the owner are being deleted (account removed): the rule does not apply.</param>
    public async Task RevokeAsync(Guid ownerUserId, ICloudCredentials credentials, Guid? exceptEventId, Guid? exceptConnectionId,
        CancellationToken cancellationToken, bool allOfOwnerGo = false)
    {
        await access.ForgetAccessTokenAsync(credentials, cancellationToken);
        if (credentials.Provider == StorageProviderKey.Unavailable || credentials.EncryptedRefreshToken is not { } encrypted)
        {
            return;
        }

        var provider = access.Provider(credentials.Provider);
        if (!provider.CanRevoke)
        {
            return;
        }

        if (provider.RevokeEndsWholeGrant && !allOfOwnerGo && await events.AccountStillUsedAsync(ownerUserId, credentials.Provider,
                credentials.AccountSubject, exceptEventId, exceptConnectionId, cancellationToken))
        {
            logger.LogInformation("Token of {Credentials} deleted without revoke: the account is used by another event", credentials.CredentialsKey);
            return;
        }

        try
        {
            await provider.RevokeAsync(protector.Unprotect(encrypted, credentials.KeyId), cancellationToken);
        }
        catch (Exception exception) when (exception is StorageException or HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Revoking the token of {Credentials} failed ({Error}); it is deleted anyway",
                credentials.CredentialsKey, exception.GetType().Name);
        }
    }
}
