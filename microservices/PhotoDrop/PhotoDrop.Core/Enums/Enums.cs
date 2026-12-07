namespace PhotoDrop.Core.Enums;

/// <summary>Cloud a connection belongs to (Google Drive or an unavailable historical value).</summary>
public enum StorageProviderKey
{
    Google,
    Unavailable,
}

/// <summary>Life cycle of an event (§ 3.1): active → closed ↔ archived; reopen goes back to active.</summary>
public enum EventStatus
{
    Active,
    Closed,
    Archived,
}

/// <summary>State of the event's cloud connection: working, lost (token revoked, no space) or ended after closing.</summary>
public enum StorageStatus
{
    Active,
    Error,
    Ended,
}

/// <summary>Whether the guest page asks for the guest's name.</summary>
public enum GuestNameMode
{
    Optional,
    Required,
    Hidden,
}

public enum UploadStatus
{
    Pending,
    Done,
    Rejected,
    Expired,
    Deleted,
}

/// <summary>How the guest's browser sends the bytes: straight to the cloud (variant A) or through PhotoDrop (variant B).</summary>
public enum UploadMode
{
    Direct,
    Proxy,
}
