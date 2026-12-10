using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Storage;

namespace PhotoDrop.Core.Entities;

/// <summary>
/// A cloud connection made in step 2 of the wizard, before the event exists (§ 4.2). Used by at most one event: creating
/// the event (or re-linking one) moves it into <see cref="EventStorage"/> and deletes this row. Unused rows are revoked
/// and deleted after <see cref="Lifetime"/>.
/// </summary>
public class PendingConnection : ICloudCredentials
{
    public string CredentialsKey => $"p:{Id}";

    byte[]? ICloudCredentials.EncryptedRefreshToken => EncryptedRefreshToken;

    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    private PendingConnection()
    {
    }

    public PendingConnection(Guid ownerUserId, StorageProviderKey provider, string accountEmail, string accountSubject,
        byte[] encryptedRefreshToken, string keyId, string scopes, Guid? eventId, DateTime now)
    {
        Id = Guid.CreateVersion7();
        OwnerUserId = ownerUserId;
        Provider = provider;
        AccountEmail = accountEmail;
        AccountSubject = accountSubject;
        EncryptedRefreshToken = encryptedRefreshToken;
        KeyId = keyId;
        Scopes = scopes;
        EventId = eventId;
        CreatedAt = now;
        ExpiresAt = now + Lifetime;
    }

    public Guid Id { get; private set; }
    public Guid OwnerUserId { get; private set; }
    public StorageProviderKey Provider { get; private set; }
    public string AccountEmail { get; private set; } = string.Empty;
    public string AccountSubject { get; private set; } = string.Empty;
    public byte[] EncryptedRefreshToken { get; private set; } = [];
    public string KeyId { get; private set; } = string.Empty;
    public string Scopes { get; private set; } = string.Empty;

    /// <summary>Event being re-connected ("Połącz ponownie"), or null in the wizard of a new event.</summary>
    public Guid? EventId { get; private set; }

    /// <summary>Folder chosen in the wizard: the id once it exists (existing folder or created by the test).</summary>
    public string? FolderId { get; private set; }
    public string? FolderName { get; private set; }
    public string? FolderWebUrl { get; private set; }
    public ConnectionTestResult? LastTest { get; private set; }
    public bool LastTestOk { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }

    public bool IsExpiredAt(DateTime now) => ExpiresAt <= now;

    /// <summary>Picks the folder; a different folder makes the last test meaningless.</summary>
    public void ChooseFolder(string? folderId, string name, string? webUrl)
    {
        FolderId = folderId;
        FolderName = name;
        FolderWebUrl = webUrl;
        ResetTest();
    }

    /// <summary>The test created or found the folder.</summary>
    public void FolderResolved(StorageFolder folder)
    {
        FolderId = folder.Id;
        FolderName = folder.Name;
        FolderWebUrl = folder.WebUrl;
    }

    public void Tested(ConnectionTestResult result)
    {
        LastTest = result;
        LastTestOk = result.Ok;
    }

    /// <summary>The cloud gave a new refresh token while refreshing (rotation).</summary>
    public void RotateRefreshToken(byte[] encrypted, string keyId)
    {
        EncryptedRefreshToken = encrypted;
        KeyId = keyId;
    }

    private void ResetTest()
    {
        LastTest = null;
        LastTestOk = false;
    }
}
