using PhotoDrop.Core.Enums;

namespace PhotoDrop.Core.Entities;

/// <summary>
/// One guest file (§ 4.2). Only metadata: the content goes from the browser (or through PhotoDrop in memory) to the
/// organizer's cloud. <see cref="DeviceId"/> and <see cref="GuestName"/> are guest data deleted with the event.
/// </summary>
public class Upload
{
    public const int GuestNameMaxLength = 60;
    public const int OriginalNameMaxLength = 255;

    private Upload()
    {
    }

    public Upload(Guid eventId, Guid deviceId, string? guestName, string originalName, string mimeType, long declaredBytes,
        UploadMode mode, string folderId, DateTime now)
    {
        Id = Guid.CreateVersion7();
        EventId = eventId;
        DeviceId = deviceId;
        GuestName = guestName;
        OriginalName = originalName;
        MimeType = mimeType;
        DeclaredBytes = declaredBytes;
        Mode = mode;
        FolderId = folderId;
        Status = UploadStatus.Pending;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid EventId { get; private set; }
    public Guid DeviceId { get; private set; }
    public string? GuestName { get; private set; }
    public string OriginalName { get; private set; } = string.Empty;
    public string MimeType { get; private set; } = string.Empty;
    public long DeclaredBytes { get; private set; }
    public UploadMode Mode { get; private set; }

    /// <summary>The cloud folder the file was started into. A gallery shows only files of the current folder.</summary>
    public string FolderId { get; private set; } = string.Empty;
    public string? DriveFileId { get; private set; }
    public string? WebViewLink { get; private set; }
    public UploadStatus Status { get; private set; }
    public string? RejectReason { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    public bool IsVideo => MimeType.StartsWith("video/", StringComparison.Ordinal);

    /// <summary>The upload mode selected for this transfer.</summary>
    public void UseMode(UploadMode mode) => Mode = mode;

    public void Complete(string fileId, string? webViewLink, DateTime now)
    {
        DriveFileId = fileId;
        WebViewLink = webViewLink;
        Status = UploadStatus.Done;
        CompletedAt = now;
    }

    public void Reject(string reason, DateTime now)
    {
        Status = UploadStatus.Rejected;
        RejectReason = reason;
        CompletedAt = now;
    }

    public void Expire(DateTime now)
    {
        Status = UploadStatus.Expired;
        CompletedAt = now;
    }

    public void Abort(DateTime now) => Expire(now);

    public void MarkDeleted(DateTime now)
    {
        Status = UploadStatus.Deleted;
        CompletedAt ??= now;
    }
}
