using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Storage;

namespace PhotoDrop.Core.Entities;

/// <summary>
/// The cloud connection of one event (§ 4.2, 1–1 with <see cref="PhotoEvent"/>). Lives only while the event is active:
/// closing ends it, and <see cref="RevokeAfter"/> (closing + <see cref="UploadGrace"/>) later the token is deleted and,
/// by the rule of § 4.3a, revoked at the cloud. The folder stays known so the organizer can open it.
/// </summary>
public class EventStorage : ICloudCredentials
{
    public string CredentialsKey => $"e:{EventId}";

    /// <summary>Uploads started before closing may finish within this window (§ 3.1).</summary>
    public static readonly TimeSpan UploadGrace = TimeSpan.FromMinutes(30);

    private EventStorage()
    {
    }

    public EventStorage(Guid eventId, PendingConnection connection, DateTime now)
    {
        EventId = eventId;
        Connect(connection, now);
    }

    public Guid EventId { get; private set; }
    public StorageProviderKey Provider { get; private set; }
    public string AccountEmail { get; private set; } = string.Empty;
    public string AccountSubject { get; private set; } = string.Empty;

    /// <summary>AES-GCM encrypted refresh token; null once deleted after closing.</summary>
    public byte[]? EncryptedRefreshToken { get; private set; }
    public string KeyId { get; private set; } = string.Empty;
    public string Scopes { get; private set; } = string.Empty;
    public string FolderId { get; private set; } = string.Empty;
    public string FolderName { get; private set; } = string.Empty;
    public string? FolderWebUrl { get; private set; }

    /// <summary>The folder used before the last change of folder (one level of history; the owner can still open it).</summary>
    public string? PreviousFolderId { get; private set; }
    public string? PreviousFolderName { get; private set; }
    public string? PreviousFolderWebUrl { get; private set; }
    public DateTime? PreviousFolderChangedAt { get; private set; }

    public StorageStatus Status { get; private set; }

    /// <summary>Code of the problem when <see cref="Status"/> is error (<c>TOKEN_INVALID</c>, <c>STORAGE_FULL</c>, …).</summary>
    public string? LastError { get; private set; }

    public DateTime? LastTestAt { get; private set; }
    public bool LastTestOk { get; private set; }

    /// <summary>The daily test found less than 1 GB free (banner and one notification).</summary>
    public bool LowSpace { get; private set; }
    public DateTime ConnectedAt { get; private set; }
    public DateTime? EndedAt { get; private set; }
    public DateTime? RevokeAfter { get; private set; }

    /// <summary>When the owner was told about <see cref="LastError"/> (once per connection).</summary>
    public DateTime? ErrorNotifiedAt { get; private set; }
    public DateTime? LowSpaceNotifiedAt { get; private set; }

    public bool HasToken => EncryptedRefreshToken is not null;

    /// <summary>Takes over a tested wizard connection (create, reopen, "Połącz ponownie").</summary>
    public void Connect(PendingConnection connection, DateTime now)
    {
        var newFolderId = connection.FolderId ?? throw new InvalidOperationException("A tested connection has a folder.");
        if (FolderId.Length > 0 && FolderId != newFolderId)
        {
            // A different folder: the current one becomes "previous" (going back swaps them).
            PreviousFolderId = FolderId;
            PreviousFolderName = FolderName;
            PreviousFolderWebUrl = FolderWebUrl;
            PreviousFolderChangedAt = now;
        }

        Provider = connection.Provider;
        AccountEmail = connection.AccountEmail;
        AccountSubject = connection.AccountSubject;
        EncryptedRefreshToken = connection.EncryptedRefreshToken;
        KeyId = connection.KeyId;
        Scopes = connection.Scopes;
        FolderId = newFolderId;
        FolderName = connection.FolderName ?? string.Empty;
        FolderWebUrl = connection.FolderWebUrl;
        Status = StorageStatus.Active;
        LastError = null;
        LastTestAt = connection.LastTest?.TestedAt;
        LastTestOk = connection.LastTestOk;
        LowSpace = connection.LastTest?.Steps.Any(s => s.Code == "LOW_SPACE") ?? false;
        ConnectedAt = now;
        EndedAt = null;
        RevokeAfter = null;
        ErrorNotifiedAt = null;
        LowSpaceNotifiedAt = null;
    }

    /// <summary>The event closed: no new uploads, the token goes after the grace window.</summary>
    public void End(DateTime now)
    {
        if (Status == StorageStatus.Ended)
        {
            return;
        }

        Status = StorageStatus.Ended;
        EndedAt = now;
        RevokeAfter = now + UploadGrace;
    }

    /// <summary>The token was deleted (and revoked when allowed).</summary>
    public void ForgetToken()
    {
        EncryptedRefreshToken = null;
        RevokeAfter = null;
    }

    public void Failed(string code)
    {
        if (Status == StorageStatus.Ended)
        {
            return;
        }

        if (Status != StorageStatus.Error || LastError != code)
        {
            ErrorNotifiedAt = null;
        }

        Status = StorageStatus.Error;
        LastError = code;
    }

    public void Tested(ConnectionTestResult result)
    {
        LastTestAt = result.TestedAt;
        LastTestOk = result.Ok;
        LowSpace = result.Steps.Any(s => s.Code == "LOW_SPACE");
        if (result.Ok && Status == StorageStatus.Error)
        {
            Status = StorageStatus.Active;
            LastError = null;
        }
    }

    public void ErrorNotified(DateTime now) => ErrorNotifiedAt = now;
    public void LowSpaceNotified(DateTime now) => LowSpaceNotifiedAt = now;

    public void RotateRefreshToken(byte[] encrypted, string keyId)
    {
        EncryptedRefreshToken = encrypted;
        KeyId = keyId;
    }
}
