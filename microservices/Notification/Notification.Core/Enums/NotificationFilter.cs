namespace Notification.Core.Enums;

/// <summary>Tabs of the notification panel.</summary>
public enum NotificationFilter
{
    /// <summary>"Wszystkie".</summary>
    All = 0,

    /// <summary>"Aktualizacje": <see cref="NotificationType.Update"/>.</summary>
    Updates = 1,

    /// <summary>"Od administratora" (key kept as <c>messages</c>): <see cref="NotificationType.Admin"/>.</summary>
    Messages = 2
}
