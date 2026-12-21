using System.Globalization;
using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Repositories;
using PhotoDrop.Core.Resources;
using PhotoDrop.Core.Storage;

namespace PhotoDrop.Application.Mapping;

/// <summary>Manual mapping to the DTOs of § 5. Nothing secret is copied: no token, key or upload session URL.</summary>
public static class PhotoDropMapping
{
    public static string GuestUrl(string publicBaseUrl, string code) => $"{publicBaseUrl.TrimEnd('/')}/e/{code}";

    public static TestStepDto ToDto(this ConnectionTestStep step) =>
        new(step.Key, step.Status, step.Code, StepMessage(step), step.DurationMs);

    public static TestResultDto ToDto(this ConnectionTestResult result) =>
        new(result.Ok, result.TestedAt, result.Steps.Select(ToDto).ToList());

    /// <summary>Text of a step in the request language: by problem code, otherwise by step and status.</summary>
    public static string StepMessage(ConnectionTestStep step)
    {
        var key = step.Code is { } code ? $"Test_{code}" : $"Test_{step.Key}_{step.Status}{(step.Value is null ? "_NoValue" : "")}";
        if (step.Code is null && step.Value is null && PhotoDropMessages.ResourceManager.GetString(key, CultureInfo.CurrentUICulture) is null)
        {
            key = $"Test_{step.Key}_{step.Status}";
        }

        var text = PhotoDropMessages.ResourceManager.GetString(key, CultureInfo.CurrentUICulture)
                   ?? PhotoDropMessages.ResourceManager.GetString($"Test_{step.Status}", CultureInfo.CurrentUICulture)
                   ?? step.Status;
        return step.Value is { } value ? string.Format(CultureInfo.CurrentUICulture, text, value) : text;
    }

    public static PendingConnectionDto ToDto(this PendingConnection connection) =>
        new(connection.Id, connection.Provider.ToValue(), connection.AccountEmail,
            connection.FolderName is { } name ? new FolderDto(connection.FolderId, name, connection.FolderWebUrl) : null,
            connection.LastTest?.ToDto(), connection.ExpiresAt);

    public static EventStorageDto ToDto(this EventStorage storage, PhotoEvent photoEvent, int previousFolderPhotos = 0) =>
        new(storage.Provider.ToValue(), storage.AccountEmail, storage.Status.ToValue(), storage.LastError,
            new EventFolderDto(storage.FolderId, storage.FolderName, storage.FolderWebUrl), storage.LastTestAt, storage.LastTestOk,
            storage.LowSpace, storage.Status == StorageStatus.Ended ? storage.EndedAt : photoEvent.ClosesAt,
            storage is { PreviousFolderId: not null, PreviousFolderName: { } previousName, PreviousFolderChangedAt: { } changedAt }
                ? new PreviousFolderDto(previousName, storage.PreviousFolderWebUrl, previousFolderPhotos, changedAt)
                : null);

    public static EventRulesDto Rules(this PhotoEvent photoEvent) =>
        new(photoEvent.ClosesAt, photoEvent.GuestNameMode.ToValue(), photoEvent.PerDeviceLimit, photoEvent.AllowVideos,
            photoEvent.PinHash is not null, photoEvent.NotifyOwner);

    public static EndReminderDto EndReminder(this PhotoEvent photoEvent) => photoEvent switch
    {
        { EndReminderSentAt: { } sentAt } => new(photoEvent.EndReminderEnabled, "sent", null, sentAt),
        { EndReminderEnabled: true } => new(true, "scheduled", photoEvent.EndReminderScheduledFor, null),
        _ => new(false, "off", null, null),
    };

    public static PhotoEventDto ToDto(this PhotoEvent photoEvent, EventStatsDto stats, string publicBaseUrl, int previousFolderPhotos = 0) =>
        new(photoEvent.Id, photoEvent.Name, photoEvent.EventDate, photoEvent.OrganizerLabel, photoEvent.Greeting,
            photoEvent.CoverFileId is not null, photoEvent.Status.ToValue(), photoEvent.ClosesAt, photoEvent.ClosedAt,
            photoEvent.ArchivedAt, photoEvent.Code, GuestUrl(publicBaseUrl, photoEvent.Code), photoEvent.Storage?.ToDto(photoEvent, previousFolderPhotos),
            photoEvent.Rules(), photoEvent.EndReminder(), stats, photoEvent.CreatedAt);

    public static PhotoEventListItemDto ToListItem(this EventListRow row, string publicBaseUrl) =>
        new(row.Event.Id, row.Event.Name, row.Event.EventDate, row.Event.Status.ToValue(), row.Event.Storage?.Status.ToValue(),
            row.Event.Storage?.Provider.ToValue(), row.Event.ClosesAt, row.Event.ClosedAt, row.Photos, row.Guests, row.Event.Code,
            GuestUrl(publicBaseUrl, row.Event.Code), row.Event.CoverFileId is not null);

    public static UploadDto ToDto(this Upload upload) =>
        new(upload.Id, upload.GuestName, upload.MimeType, upload.DeclaredBytes, upload.Status.ToValue(), upload.CreatedAt,
            upload.WebViewLink, upload.OriginalName, upload.CompletedAt);
}
