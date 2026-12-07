using PhotoDrop.Core.Enums;

namespace PhotoDrop.Core.Entities;

/// <summary>Something holding an encrypted refresh token: a wizard connection or an event's storage.</summary>
public interface ICloudCredentials
{
    /// <summary>Stable key for cached access tokens (<c>p:{id}</c> / <c>e:{eventId}</c>).</summary>
    string CredentialsKey { get; }
    StorageProviderKey Provider { get; }
    string AccountSubject { get; }
    byte[]? EncryptedRefreshToken { get; }
    string KeyId { get; }
    void RotateRefreshToken(byte[] encrypted, string keyId);
}
