using System.ComponentModel.DataAnnotations;
namespace PhotoDrop.Core.DTO;

// Responses of § 5 (HANDOFF "Zmiany kontraktu" 2026-12-06). Never carry tokens or upload session URLs, except
// UploadStartDto.UploadUrl, which goes to the guest's browser only (direct variant).

public sealed record ProviderDto([property: AllowedValues("google", "unavailable")] string Key, string Name, bool Enabled, string FreeQuotaHint);

public sealed record AuthorizationUrlDto(string AuthorizationUrl);

public sealed record FolderDto(string? Id, string Name, string? WebUrl);

public sealed record OwnFolderDto(string Id, string Name, DateTime? CreatedAt);

public sealed record QuotaDto(long UsedBytes, long? LimitBytes);

public sealed record TestStepDto(string Key, [property: AllowedValues("ok", "warn", "fail", "skipped")] string Status, string? Code, string Message, long DurationMs);

public sealed record TestResultDto(bool Ok, DateTime TestedAt, IReadOnlyList<TestStepDto> Steps);

public sealed record PendingConnectionDto(Guid Id, [property: AllowedValues("google", "unavailable")] string Provider, string AccountEmail, FolderDto? Folder,
    TestResultDto? LastTest, DateTime ExpiresAt);

/// <summary>Instructions for step 4 of the test: send <c>Size</c> bytes like a guest would.</summary>
public sealed record BrowserUploadDto([property: AllowedValues("direct", "proxy")] string Mode, string? UploadUrl, string? Method, IReadOnlyDictionary<string, string> Headers,
    long Size, int ChunkSize, string? ProxyPath);

/// <summary>Started test: steps 1–3 done; <c>BrowserUpload</c> null when they failed (then <c>Result</c> is final).</summary>
public sealed record TestStartDto(Guid TestId, IReadOnlyList<TestStepDto> Steps, BrowserUploadDto? BrowserUpload, TestResultDto? Result);

public sealed record EventFolderDto(string Id, string Name, string? WebUrl);

/// <summary>The folder used before the last change of folder: its name, link and how many photos stayed there.</summary>
public sealed record PreviousFolderDto(string Name, string? WebUrl, int Photos, DateTime ChangedAt);

public sealed record EventStorageDto([property: AllowedValues("google", "unavailable")] string Provider, string AccountEmail, [property: AllowedValues("active", "error", "ended")] string Status, string? Error, EventFolderDto Folder,
    DateTime? LastTestAt, bool LastTestOk, bool LowSpace, DateTime? EndsAt, PreviousFolderDto? PreviousFolder);

public sealed record EventRulesDto(DateTime? ClosesAt, [property: AllowedValues("none", "optional", "required")] string GuestNameMode, int? PerDeviceLimit, bool AllowVideos,
    bool RequiresPin, bool NotifyOwner);

public sealed record EventStatsDto(int Photos, int Guests, long Bytes, DateTime? LastUploadAt);

/// <summary>The reminder e-mail before the end of the collection (off by default).</summary>
/// <param name="Enabled">The owner asked for the reminder and it is still going to be sent.</param>
/// <param name="Status"><c>off</c> nothing will be sent; <c>scheduled</c> waits for <paramref name="ScheduledFor"/> (or goes out within minutes when that moment has passed); <c>sent</c> was handed to the mailer once (delivery is not confirmed).</param>
/// <param name="ScheduledFor">Only when scheduled: 24 h before <c>closesAt</c> (UTC).</param>
/// <param name="SentAt">When the reminder was handed to the mailer (UTC); it is never sent again.</param>
public sealed record EndReminderDto(bool Enabled, [property: AllowedValues("off", "scheduled", "sent")] string Status, DateTime? ScheduledFor, DateTime? SentAt);

public sealed record PhotoEventDto(Guid Id, string Name, DateOnly? EventDate, string? OrganizerLabel, string? Greeting,
    bool HasCover, [property: AllowedValues("active", "closed", "archived")] string Status, DateTime? ClosesAt, DateTime? ClosedAt, DateTime? ArchivedAt, string Code, string GuestUrl,
    EventStorageDto? Storage, EventRulesDto Rules, EndReminderDto EndReminder, EventStatsDto Stats, DateTime CreatedAt);

public sealed record PhotoEventListItemDto(Guid Id, string Name, DateOnly? EventDate, [property: AllowedValues("active", "closed", "archived")] string Status, [property: AllowedValues("active", "error", "ended")] string? StorageStatus,
    [property: AllowedValues("google", "unavailable")] string? Provider, DateTime? ClosesAt, DateTime? ClosedAt, int Photos, int Guests, string Code, string GuestUrl, bool HasCover);

public sealed record EventCountsDto(int Active, int Closed, int Archived);

public sealed record PhotoEventPageDto(IReadOnlyList<PhotoEventListItemDto> Items, string? NextCursor, EventCountsDto Counts);

/// <param name="FileName">Original file name from the guest (text only, never HTML).</param>
/// <param name="CompletedAt">When the upload finished (UTC); null while it is still pending.</param>
public sealed record UploadDto(Guid Id, string? GuestName, string MimeType, long Bytes, string Status, DateTime CreatedAt,
    string? DriveWebViewLink, string FileName, DateTime? CompletedAt);

/// <summary>One photo of a bulk delete that was not removed.</summary>
/// <param name="Code"><c>notFound</c> (not a photo of this collection, or it does not exist), <c>storageUnavailable</c> (the cloud connection
/// does not work: token, permissions, policy), <c>storageError</c> (any other cloud failure, e.g. full storage or network).</param>
public sealed record UploadDeleteFailureDto(Guid Id, [property: AllowedValues("notFound", "storageUnavailable", "storageError")] string Code);

/// <summary>Partial result of a bulk delete: <c>Deleted</c> includes photos that were already deleted; both lists keep the request order.</summary>
public sealed record DeleteUploadsResultDto(IReadOnlyList<Guid> Deleted, IReadOnlyList<UploadDeleteFailureDto> Failed);

public sealed record UploadPageDto(IReadOnlyList<UploadDto> Items, string? NextCursor);

public sealed record TopGuestDto(string? Name, int Count);

public sealed record EventFullStatsDto(int Photos, int Videos, int Guests, long Bytes, DateTime? LastUploadAt,
    IReadOnlyList<TopGuestDto> TopGuests);

public sealed record SummaryEventDto(Guid Id, string Name, int Photos, DateTime? ClosesAt, [property: AllowedValues("active", "closed", "archived")] string Status);

public sealed record PhotoDropSummaryDto(int ActiveEvents, int PhotosTotal, int PhotosToday, IReadOnlyList<SummaryEventDto> Events);

// ---- guest

public sealed record GuestLimitsDto(int? PerDevice, long MaxPhotoBytes, long? MaxVideoBytes, IReadOnlyList<string> Accept);

public sealed record GuestEventDto(string Name, DateOnly? EventDate, string? OrganizerLabel, string? Greeting, bool HasCover,
    [property: AllowedValues("none", "optional", "required")] string GuestNameMode, bool RequiresPin, GuestLimitsDto Limits, DateTime? ClosesAt);

public sealed record PinTokenDto(string PinToken, DateTime ExpiresAt);

public sealed record DeviceStatusDto(int UploadedCount, int? Remaining);

public sealed record UploadStartDto(Guid UploadId, [property: AllowedValues("direct", "proxy")] string Mode, string? UploadUrl, string? Method,
    IReadOnlyDictionary<string, string>? Headers, int ChunkSize);

public sealed record UploadCompletedDto(string Status, int UploadedCount, int? Remaining);

public sealed record UploadProgressDto(long ReceivedBytes);
