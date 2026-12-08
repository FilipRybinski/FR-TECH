namespace Notification.Core.Enums;

public enum NotificationType
{
    /// <summary>Application update; always public.</summary>
    Update = 0,

    /// <summary>From the administrator: a public announcement or a personal message.</summary>
    Admin = 1

    // 2 was "User" (user-to-user messages), removed on 2026-12-06 (docs/archive/CLEANUP-AND-SESSION.md § 2).
}
