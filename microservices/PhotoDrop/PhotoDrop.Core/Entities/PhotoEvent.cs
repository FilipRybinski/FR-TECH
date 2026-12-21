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

    /// <summary>How long before <see cref="ClosesAt"/> the end reminder is sent.</summary>
    public static readonly TimeSpan EndReminderLead = TimeSpan.FromHours(24);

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

    /// <summary>
    /// The owner asked for one e-mail <see cref="EndReminderLead"/> before <see cref="ClosesAt"/> (off by default).
    /// Turned off by closing the collection or removing its end date. The moment of sending is not stored: it is computed
    /// from <see cref="ClosesAt"/>, so moving the date moves the reminder.
    /// </summary>
    public bool EndReminderEnabled { get; private set; }

    /// <summary>When the reminder was handed to the mailer. Never cleared: one reminder per collection, ever.</summary>
    public DateTime? EndReminderSentAt { get; private set; }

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
        EndReminderEnabled = false;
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

    /// <summary>The moment the reminder is due (<see cref="ClosesAt"/> minus 24 h); null without an end date.</summary>
    public DateTime? EndReminderScheduledFor => ClosesAt - EndReminderLead;

    /// <summary>
    /// Turns the reminder before the end on or off. Turning it on needs an active collection with an end date in the future
    /// that has not sent the reminder yet; turning it off is always allowed (and idempotent) except in the archive. Once the
    /// reminder was sent it is final: turning it off changes nothing and the status stays <c>sent</c>.
    /// </summary>
    public void SetEndReminder(bool enabled, DateTime now)
    {
        EnsureNotArchived();
        if (enabled)
        {
            if (!IsActive || ClosesAt is not { } closesAt || closesAt <= now || EndReminderSentAt is not null)
            {
                throw new EndReminderUnavailableException();
            }
        }

        if (EndReminderEnabled == enabled || EndReminderSentAt is not null)
        {
            return;
        }

        EndReminderEnabled = enabled;
        UpdatedAt = now;
    }

    /// <summary>
    /// The reminder should go out now: it is on, not sent yet, the collection is open and not suspended, the end is still ahead
    /// and less than 24 h away. A collection enabled late (less than 24 h before the end) is due at once.
    /// </summary>
    public bool IsEndReminderDue(DateTime now) =>
        EndReminderEnabled
        && EndReminderSentAt is null
        && IsActive
        && OwnerSuspendedAt is null
        && ClosesAt is { } closesAt
        && now < closesAt
        && closesAt - EndReminderLead <= now;

    /// <summary>The reminder was handed to the mailer (in the same transaction as this change).</summary>
    public void EndReminderSent(DateTime now)
    {
        EndReminderSentAt = now;
        UpdatedAt = now;
    }

    /// <summary>
    /// Turns the reminder off without sending it (the owner is gone or has no verified address). A plain switch-off, so the
    /// job does not try again.
    /// </summary>
    public void CancelEndReminder(DateTime now)
    {
        if (!EndReminderEnabled)
        {
            return;
        }

        EndReminderEnabled = false;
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
        if (ClosesAt is null)
        {
            EndReminderEnabled = false;
        }

        GuestNameMode = rules.GuestNameMode;
        PerDeviceLimit = rules.PerDeviceLimit;
        AllowVideos = rules.AllowVideos;
        if (!keepPin)
        {
            PinHash = rules.PinHash;
        }

        NotifyOwner = rules.NotifyOwner;
    }

    /// <summary>Archived collections are read only; call before any side effect (e.g. a file operation).</summary>
    public void EnsureNotArchived()
    {
        if (Status == EventStatus.Archived)
        {
            throw new EventArchivedException();
        }
    }
}
