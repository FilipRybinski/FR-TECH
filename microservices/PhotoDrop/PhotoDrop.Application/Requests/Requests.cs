using System.Text.Json.Serialization;

namespace PhotoDrop.Application.Requests;

// Bodies of § 5. Server-side values (user id, time) never come from them.

/// <param name="ReturnTo">Frontend path to come back to (only <c>/app/photo-drop…</c>).</param>
/// <param name="EventId">Event being re-connected ("Połącz ponownie", reopen).</param>
public sealed record StartConnectionRequest(string? ReturnTo = null, Guid? EventId = null);

/// <param name="Mode"><c>new</c> (create <paramref name="Name"/>) or <c>existing</c> (<paramref name="FolderId"/> created earlier by FR-TECH).</param>
public sealed record ChooseFolderRequest(string Mode, string? FolderId, string Name);

/// <param name="Size">Bytes of the test image the browser will send (default 40 KB).</param>
public sealed record StartTestRequest(long? Size = null);

/// <param name="BrowserOk">Whether the browser managed to send the test image.</param>
public sealed record CompleteTestRequest(bool BrowserOk, long? DurationMs = null);

/// <param name="ClosesAt">Automatic close (UTC); null = manual.</param>
/// <param name="GuestNameMode"><c>none</c>, <c>optional</c> or <c>required</c>.</param>
/// <param name="PerDeviceLimit">50, 100, 200 or null (no limit).</param>
/// <param name="Pin">4–6 digits; null = no PIN (unless <paramref name="KeepPin"/>).</param>
/// <param name="KeepPin">Update only: keep the current PIN without knowing it.</param>
public sealed record EventRulesRequest(DateTime? ClosesAt, string GuestNameMode, int? PerDeviceLimit, bool AllowVideos,
    string? Pin, bool NotifyOwner, bool KeepPin = false);

/// <summary>Fields shared by create and update, validated by one rule set.</summary>
public interface IEventDetailsRequest
{
    string Name { get; }
    string? OrganizerLabel { get; }
    string? Greeting { get; }
    EventRulesRequest Rules { get; }
}

public sealed record CreatePhotoEventRequest(string Name, DateOnly? EventDate, string? OrganizerLabel, string? Greeting,
    Guid PendingConnectionId, EventRulesRequest Rules) : IEventDetailsRequest;

public sealed record UpdatePhotoEventRequest(string Name, DateOnly? EventDate, string? OrganizerLabel, string? Greeting,
    EventRulesRequest Rules) : IEventDetailsRequest;

public sealed record CloseEventRequest(bool Archive = false);

/// <param name="Enabled">Required: true turns the reminder before the end on, false turns it off.</param>
public sealed record EndReminderRequest([property: JsonRequired] bool Enabled);

/// <param name="Ids">1 to 100 different photo ids of this collection.</param>
public sealed record DeleteUploadsRequest(IReadOnlyList<Guid> Ids);

public sealed record ReopenEventRequest(Guid PendingConnectionId, DateTime? ClosesAt = null);

public sealed record ReplaceStorageRequest(Guid PendingConnectionId);

// ---- guest

public sealed record VerifyPinRequest(string Pin, Guid DeviceId);

public sealed record BeginUploadRequest(string FileName, string MimeType, long Size, Guid DeviceId, string? GuestName = null,
    string? PinToken = null);

public sealed record DeviceRequest(Guid DeviceId);
