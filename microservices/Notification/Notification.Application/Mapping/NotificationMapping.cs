using Notification.Core.DTO;
using Notification.Core.Entities;
using Notification.Core.Enums;
using Notification.Core.Resources;

namespace Notification.Application.Mapping;

/// <summary>
/// Maps to the API shape. The label is in the current UI culture (the request language, or the language set
/// with <c>LanguageScope</c> for pushes and e-mails); titles are shown as their authors wrote them.
/// </summary>
public static class NotificationMapping
{
    public static NotificationDto ToDto(this NotificationView view) => new(
        view.Id,
        ToApi(view.Type),
        ToApi(view.Audience),
        Label(view.Type),
        view.Title,
        view.Text,
        AsUtc(view.CreatedAt),
        view.Read,
        view.Link);

    public static NotificationDto ToDto(this NotificationItem item) => item.ToView().ToDto();

    public static NotificationView ToView(this NotificationItem item) => new(
        item.Id, item.Type, item.Audience, item.Title, item.Text, item.Link, item.CreatedAt, false);

    public static string Label(NotificationType type) => type switch
    {
        NotificationType.Update => NotificationMessages.Label_Update,
        NotificationType.Admin => NotificationMessages.Label_Admin,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
    };

    public static string ToApi(NotificationType type) => type switch
    {
        NotificationType.Update => "update",
        NotificationType.Admin => "admin",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
    };

    public static string ToApi(NotificationAudience audience) => audience == NotificationAudience.Public ? "public" : "user";

    /// <summary>"all" | "updates" | "messages" (case-insensitive); anything else is null.</summary>
    public static NotificationFilter? ParseFilter(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" or "all" => NotificationFilter.All,
        "updates" => NotificationFilter.Updates,
        "messages" => NotificationFilter.Messages,
        _ => null
    };

    /// <summary>
    /// Inbox status: "all" (also empty) or "unread", case-insensitive. Returns whether only unread notifications
    /// are wanted; anything else is null.
    /// </summary>
    public static bool? ParseInboxUnreadOnly(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" or "all" => false,
        "unread" => true,
        _ => null
    };

    /// <summary>Postgres returns timestamps without a kind; they are stored in UTC.</summary>
    public static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
