using PhotoDrop.Core.Enums;
using Shared.Core.Exceptions;

namespace PhotoDrop.Core.Exceptions;

// Codes are part of the frontend contract (HANDOFF "Zmiany kontraktu"); the resx key is the class name without "Exception".

/// <summary>No such event of this owner (someone else's id gives 404 too, not 403), or no such guest code.</summary>
public sealed class EventNotFoundException() : CustomException("The event was not found")
{
    public override int StatusCode => 404;
    public override string Code => "EVENT_NOT_FOUND";
}

/// <summary>Guest page of a closed or archived event: 410 with the event name for "Zbiórka zakończona".</summary>
public sealed class EventClosedException(string eventName) : CustomException("The event is closed")
{
    public override int StatusCode => 410;
    public override string Code => "EVENT_CLOSED";
    public override IReadOnlyDictionary<string, object?> Details => new Dictionary<string, object?> { ["eventName"] = eventName };
}

/// <summary>The event's cloud cannot be reached (token revoked, no space): "Zbiórka chwilowo niedostępna".</summary>
public sealed class StorageUnavailableException(string eventName) : CustomException("The event's cloud storage is unavailable")
{
    public override int StatusCode => 503;
    public override string Code => "STORAGE_UNAVAILABLE";
    public override IReadOnlyDictionary<string, object?> Details => new Dictionary<string, object?> { ["eventName"] = eventName };
}

/// <summary>A cloud call of the organizer failed for a reason the organizer can act on (code = test step code).</summary>
public sealed class StorageOperationException(string code) : CustomException($"Cloud operation failed: {code}")
{
    public override int StatusCode => 502;
    public override string Code => code;
    public override string MessageKey => "StorageOperationFailed";
}

public sealed class ProviderDisabledException() : CustomException("The cloud provider is disabled")
{
    public override int StatusCode => 404;
    public override string Code => "PROVIDER_DISABLED";
}

public sealed class ConnectionNotFoundException() : CustomException("The cloud connection was not found or expired")
{
    public override int StatusCode => 404;
    public override string Code => "CONNECTION_NOT_FOUND";
}

/// <summary>An event can be created or re-connected only with a connection whose last test passed (§ 4.7).</summary>
public sealed class ConnectionNotTestedException() : CustomException("The connection has no passed test")
{
    public override int StatusCode => 409;
    public override string Code => "CONNECTION_NOT_TESTED";
}

/// <summary>The connection belongs to a different cloud account than the event (reopen keeps the folder only on the same account).</summary>
public sealed class FolderRequiredException() : CustomException("Choose the folder before testing")
{
    public override int StatusCode => 409;
    public override string Code => "FOLDER_REQUIRED";
}

public sealed class TestNotFoundException() : CustomException("The connection test was not found or expired")
{
    public override int StatusCode => 404;
    public override string Code => "TEST_NOT_FOUND";
}

public sealed class ClosesAtInPastException() : CustomException("The closing time is in the past")
{
    public override string Code => "CLOSES_AT_IN_PAST";
}

/// <summary>The reminder before the end cannot be turned on (not active, no future end date, or already sent).</summary>
public sealed class EndReminderUnavailableException() : CustomException("The end reminder is not available for this collection")
{
    public override int StatusCode => 409;
    public override string Code => "END_REMINDER_UNAVAILABLE";
}

public sealed class EventArchivedException() : CustomException("An archived event is read-only")
{
    public override int StatusCode => 409;
    public override string Code => "EVENT_ARCHIVED";
}

/// <summary>A life-cycle transition the diagram of § 3.1 does not allow (e.g. reopen of an active event).</summary>
public sealed class InvalidEventStateException(EventStatus status, string action)
    : CustomException($"Cannot {action} an event that is {status}")
{
    public override int StatusCode => 409;
    public override string Code => "INVALID_EVENT_STATE";
}

public sealed class InvalidPinException(int attemptsLeft) : CustomException("Wrong PIN")
{
    public override int StatusCode => 401;
    public override string Code => "INVALID_PIN";
    public override IReadOnlyDictionary<string, object?> Details => new Dictionary<string, object?> { ["attemptsLeft"] = attemptsLeft };
}

public sealed class PinRequiredException() : CustomException("The event requires a PIN")
{
    public override int StatusCode => 401;
    public override string Code => "PIN_REQUIRED";
}

/// <summary>Rate limit or PIN lock-out; <c>Retry-After</c> says when to try again.</summary>
public sealed class TooManyAttemptsException(TimeSpan retryAfter) : CustomException("Too many attempts")
{
    public override int StatusCode => 429;
    public override string Code => "TOO_MANY_ATTEMPTS";
    public override object[] MessageArgs => [Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes))];
    public override TimeSpan? RetryAfter => retryAfter;
}

public sealed class FileTypeNotAllowedException() : CustomException("File type not allowed")
{
    public override string Code => "FILE_TYPE_NOT_ALLOWED";
}

public sealed class FileTooLargeException(long maxBytes) : CustomException("File too large")
{
    public override string Code => "FILE_TOO_LARGE";
    public override object[] MessageArgs => [maxBytes / (1024 * 1024)];
}

public sealed class GuestNameRequiredException() : CustomException("Guest name required")
{
    public override string Code => "GUEST_NAME_REQUIRED";
}

public sealed class DeviceLimitReachedException(int limit) : CustomException("Device limit reached")
{
    public override int StatusCode => 403;
    public override string Code => "DEVICE_LIMIT_REACHED";
    public override object[] MessageArgs => [limit];
}

public sealed class UploadNotFoundException() : CustomException("The upload was not found")
{
    public override int StatusCode => 404;
    public override string Code => "UPLOAD_NOT_FOUND";
}

/// <summary>The file is not in the cloud yet (the browser has not sent all bytes).</summary>
public sealed class UploadNotFinishedException() : CustomException("The upload is not finished")
{
    public override int StatusCode => 409;
    public override string Code => "UPLOAD_NOT_FINISHED";
}

/// <summary>The uploaded file did not match the declaration (size, type, folder) and was deleted from the cloud.</summary>
public sealed class UploadRejectedException(string reason) : CustomException($"Upload rejected: {reason}")
{
    public override int StatusCode => 422;
    public override string Code => "UPLOAD_REJECTED";
    public override IReadOnlyDictionary<string, object?> Details => new Dictionary<string, object?> { ["rejectReason"] = reason };
}

/// <summary>
/// The owner changed the cloud folder while the file was on its way: it is not saved to the new folder and is not
/// deleted from the old one. The guest sends the file again.
/// </summary>
public sealed class StorageChangedException() : CustomException("The collection folder changed during the upload")
{
    public override int StatusCode => 409;
    public override string Code => "STORAGE_CHANGED";
}

public sealed class InvalidCoverException() : CustomException("The cover must be a JPG or PNG up to 5 MB")
{
    public override string Code => "INVALID_COVER";
}
