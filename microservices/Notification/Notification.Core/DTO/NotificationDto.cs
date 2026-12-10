using System.ComponentModel.DataAnnotations;
namespace Notification.Core.DTO;

/// <summary>
/// Item of the notification list, as the frontend receives it (HTTP and SignalR).
/// <c>type</c>: update | admin, <c>audience</c>: public | user, <c>label</c>: text shown above the title.
/// </summary>
public sealed record NotificationDto(
    Guid Id,
    [property: AllowedValues("update", "admin")] string Type,
    [property: AllowedValues("public", "user")] string Audience,
    string Label,
    string Title,
    string Text,
    DateTime CreatedAt,
    bool Read,
    string? Link);
