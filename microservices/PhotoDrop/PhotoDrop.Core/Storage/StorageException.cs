namespace PhotoDrop.Core.Storage;

/// <summary>Kinds of cloud failures; they map to the test step codes (§ 4.7) and to the storage status.</summary>
public enum StorageErrorKind
{
    /// <summary>Refresh token revoked or expired (<c>invalid_grant</c>): the connection is lost.</summary>
    TokenInvalid,
    ScopeMismatch,
    /// <summary>Workspace / Microsoft 365 administrator blocks the app.</summary>
    AdminPolicy,
    AdminConsentRequired,
    StorageFull,
    NotFound,
    /// <summary>Anything else (network, 5xx, unexpected answer).</summary>
    Failed,
}

/// <summary>A cloud call failed. The message is for logs and never contains tokens, URLs with secrets or file names of guests.</summary>
public sealed class StorageException(StorageErrorKind kind, string message, Exception? inner = null) : Exception(message, inner)
{
    public StorageErrorKind Kind { get; } = kind;

    /// <summary>Whether the connection itself is broken (the event goes to storage status <c>error</c>).</summary>
    public bool BreaksConnection => Kind is StorageErrorKind.TokenInvalid or StorageErrorKind.StorageFull
        or StorageErrorKind.AdminPolicy or StorageErrorKind.ScopeMismatch;
}
