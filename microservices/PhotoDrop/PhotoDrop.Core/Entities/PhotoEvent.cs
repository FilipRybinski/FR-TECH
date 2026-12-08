using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Exceptions;

namespace PhotoDrop.Core.Entities;

/// <summary>Rules of an event chosen in step 3 of the wizard.</summary>
public sealed record EventRules(DateTime? ClosesAt, GuestNameMode GuestNameMode, int? PerDeviceLimit, bool AllowVideos,
    string? PinHash, bool NotifyOwner);

/// <summary>
/// A photo collection (wedding, birthday…) with its guest code (§ 3, § 4.2). Owns its life cycle (§ 3.1): every
/// transition is a method that refuses the ones the diagram does not allow.
/// </summary>
public class PhotoEvent
{
    public const int NameMaxLength = 80;
    public const int OrganizerLabelMaxLength = 60;
    public const int GreetingMaxLength = 500;
    public const long DefaultMaxPhotoBytes = 25L * 1024 * 1024;
    public const long DefaultMaxVideoBytes = 500L * 1024 * 1024;

    private PhotoEvent()
    {
    }

    public PhotoEvent(Guid ownerUserId, string name, DateOnly? eventDate, string? organizerLabel, string? greeting,
        string code, EventRules rules, DateTime now)
    {
        Id = Guid.CreateVersion7();
        OwnerUserId = ownerUserId;
        Code = code;
        CodeRotatedAt = now;
        Status = EventStatus.Active;
        MaxPhotoBytes = DefaultMaxPhotoBytes;
        MaxVideoBytes = DefaultMaxVideoBytes;
        CreatedAt = now;
        SetDetails(name, eventDate, organizerLabel, greeting);
        SetRules(rules, now, keepPin: false);
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid OwnerUserId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public DateOnly? EventDate { get; private set; }
    public string? OrganizerLabel { get; private set; }
    public string? Greeting { get; private set; }

    /// <summary>File id of <c>_okladka.jpg</c> in the event folder (stored in the organizer's cloud, never here).</summary>
    public string? CoverFileId { get; private set; }

    public string Code { get; private set; } = string.Empty;
    public DateTime CodeRotatedAt { get; private set; }
    public EventStatus Status { get; private set; }
    public DateTime? ClosesAt { get; private set; }
    public DateTime? ClosedAt { get; private set; }
    public DateTime? ArchivedAt { get; private set; }
    public GuestNameMode GuestNameMode { get; private set; }
    public int? PerDeviceLimit { get; private set; }
    public bool AllowVideos { get; private set; }
    public long MaxPhotoBytes { get; private set; }
    public long MaxVideoBytes { get; private set; }

    /// <summary>PBKDF2 hash of the PIN; null = no PIN.</summary>
    public string? PinHash { get; private set; }

    public bool NotifyOwner { get; private set; }
    public DateTime? LastNotifiedAt { get; private set; }

    /// <summary>Finished uploads not yet reported to the owner in the hourly summary notification.</summary>
    public int UnnotifiedUploads { get; private set; }

    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    /// <summary>Postgres <c>xmin</c>: two concurrent changes of one event do not overwrite each other.</summary>
    public uint RowVersion { get; private set; }

    public EventStorage? Storage { get; private set; }

    public bool IsActive => Status == EventStatus.Active;

    /// <summary>
    /// The owner deactivated or deleted their account (Identity <c>UserAccountSuspended</c>): the guest page answers
    /// "not found" until the account comes back. The event itself keeps its state.
    /// </summary>
    public DateTime? OwnerSuspendedAt { get; private set; }

    public void SetOwnerSuspended(bool suspended, DateTime changedAt) => OwnerSuspendedAt = suspended ? changedAt : null;

    public void AttachStorage(EventStorage storage) => Storage = storage;

    /// <summary>"Edytuj zasady": details and rules; an archived event is read-only.</summary>
    public void Update(string name, DateOnly? eventDate, string? organizerLabel, string? greeting, EventRules rules,
        bool keepPin, DateTime now)
    {
        EnsureNotArchived();
        if (rules.ClosesAt is { } closesAt && closesAt <= now && closesAt != ClosesAt && IsActive)
        {
            throw new ClosesAtInPastException();
        }

        SetDetails(name, eventDate, organizerLabel, greeting);
        SetRules(rules, now, keepPin);
        UpdatedAt = now;
    }

    /// <summary>Closes an active event, optionally straight into the archive. The connection ends with it.</summary>
    public void Close(bool archive, DateTime now)
    {
        if (!IsActive)
        {
            throw new InvalidEventStateException(Status, archive ? "archive" : "close");
        }

        Status = archive ? EventStatus.Archived : EventStatus.Closed;
        ClosedAt = now;
        ArchivedAt = archive ? now : null;
        Storage?.End(now);
        UpdatedAt = now;
    }

    /// <summary>Automatic close after <see cref="ClosesAt"/> (background job). Returns false when it is not due.</summary>
    public bool CloseIfDue(DateTime now)
    {
        if (!IsActive || ClosesAt is not { } closesAt || closesAt > now)
        {
            return false;
        }

        Close(archive: false, now);
        return true;
    }

    /// <summary>
    /// Opens a closed event again with a freshly tested connection (the caller attaches it). The code stays the same.
    /// <paramref name="closesAt"/> replaces the automatic close; one in the past is refused.
    /// </summary>
    public void Reopen(DateTime? closesAt, DateTime now)
    {
        if (Status != EventStatus.Closed)
        {
            throw new InvalidEventStateException(Status, "reopen");
        }

        if (closesAt is { } value && value <= now)
        {
            throw new ClosesAtInPastException();
        }

        Status = EventStatus.Active;
        ClosesAt = closesAt;
        ClosedAt = null;
        UpdatedAt = now;
    }

    public void Archive(DateTime now)
    {
        if (Status != EventStatus.Closed)
        {
            throw new InvalidEventStateException(Status, "archive");
        }

        Status = EventStatus.Archived;
        ArchivedAt = now;
        UpdatedAt = now;
    }

    public void Restore(DateTime now)
    {
        if (Status != EventStatus.Archived)
        {
            throw new InvalidEventStateException(Status, "restore");
        }

        Status = EventStatus.Closed;
        ArchivedAt = null;
        UpdatedAt = now;
    }

    /// <summary>New guest link; the old code stops working at once.</summary>
    public void RotateCode(string code, DateTime now)
    {
        EnsureNotArchived();
        Code = code;
        CodeRotatedAt = now;
        UpdatedAt = now;
    }

    public void SetCover(string? fileId, DateTime now)
    {
        EnsureNotArchived();
        CoverFileId = fileId;
        UpdatedAt = now;
    }

    /// <summary>A guest's upload finished: counted for the hourly summary notification.</summary>
    public void UploadFinished() => UnnotifiedUploads++;

    /// <summary>The hourly summary was sent.</summary>
    public void Notified(DateTime now)
    {
        UnnotifiedUploads = 0;
        LastNotifiedAt = now;
    }

    private void SetDetails(string name, DateOnly? eventDate, string? organizerLabel, string? greeting)
    {
        Name = name.Trim();
        EventDate = eventDate;
        OrganizerLabel = string.IsNullOrWhiteSpace(organizerLabel) ? null : organizerLabel.Trim();
        Greeting = string.IsNullOrWhiteSpace(greeting) ? null : greeting.Trim();
    }

    private void SetRules(EventRules rules, DateTime now, bool keepPin)
    {
        ClosesAt = rules.ClosesAt;
        GuestNameMode = rules.GuestNameMode;
        PerDeviceLimit = rules.PerDeviceLimit;
        AllowVideos = rules.AllowVideos;
        if (!keepPin)
        {
            PinHash = rules.PinHash;
        }

        NotifyOwner = rules.NotifyOwner;
    }

    private void EnsureNotArchived()
    {
        if (Status == EventStatus.Archived)
        {
            throw new EventArchivedException();
        }
    }
}
