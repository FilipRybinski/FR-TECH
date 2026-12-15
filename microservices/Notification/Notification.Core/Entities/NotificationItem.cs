using Notification.Core.Enums;

namespace Notification.Core.Entities;

/// <summary>
/// One notification. A public one exists once for all users; read/deleted is kept per user
/// in <see cref="NotificationState"/>. (Not named <c>Notification</c>: that is the root namespace.)
/// </summary>
public sealed class NotificationItem
{
    public const int TitleMaxLength = 120;
    public const int TextMaxLength = 1000;
    public const int LinkMaxLength = 2048;
    public const int AuthorEmailMaxLength = 254;

    private NotificationItem()
    {
    }

    private NotificationItem(
        Guid id,
        NotificationType type,
        NotificationAudience audience,
        Guid? recipientId,
        Guid? senderId,
        string title,
        string text,
        string? link,
        DateTime createdAt,
        DateTime? expiresAt)
    {
        Id = id;
        Type = type;
        Audience = audience;
        RecipientId = recipientId;
        SenderId = senderId;
        Title = title.Trim();
        Text = text.Trim();
        Link = string.IsNullOrWhiteSpace(link) ? null : link.Trim();
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public Guid Id { get; private set; }
    public NotificationType Type { get; private set; }
    public NotificationAudience Audience { get; private set; }

    /// <summary>Set only for <see cref="NotificationAudience.User"/>.</summary>
    public Guid? RecipientId { get; private set; }

    /// <summary>The administrator who sent it; null for the system and for other services.</summary>
    public Guid? SenderId { get; private set; }

    public string Title { get; private set; } = string.Empty;
    public string Text { get; private set; } = string.Empty;
    public string? Link { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }

    /// <summary>The admin send it belongs to (one message to many recipients); null for everything else.</summary>
    public Guid? BatchId { get; private set; }

    /// <summary>E-mail of the administrator who wrote it, for the "Wysłane" history; never shown in the bell.</summary>
    public string? AuthorEmail { get; private set; }

    /// <summary>"Wycofaj": a withdrawn announcement is hidden from everybody but stays in the history.</summary>
    public DateTime? WithdrawnAt { get; private set; }

    public bool IsWithdrawn => WithdrawnAt is not null;

    /// <summary>Hides a public notification from everybody. Idempotent.</summary>
    public void Withdraw(DateTime now)
    {
        if (Audience != NotificationAudience.Public)
        {
            throw new InvalidOperationException("Only public notifications can be withdrawn.");
        }

        WithdrawnAt ??= now;
    }

    public ICollection<NotificationState> States { get; private set; } = new List<NotificationState>();

    /// <summary>Public notification: an application update or an announcement.</summary>
    public static NotificationItem CreateAnnouncement(
        NotificationType type, string title, string text, string? link, DateTime? expiresAt, Guid? createdBy,
        DateTime now, Guid? id = null, string? authorEmail = null) =>
        new(id ?? Guid.CreateVersion7(), type, NotificationAudience.Public, null, createdBy,
            title, text, link, now, expiresAt) { AuthorEmail = Truncate(authorEmail, AuthorEmailMaxLength) };

    /// <summary>Personal notification from the administrator or the system (type <c>admin</c>).</summary>
    public static NotificationItem CreateDirect(
        Guid recipientId, string title, string text, string? link, Guid? senderId, DateTime now, Guid? id = null,
        Guid? batchId = null, string? authorEmail = null) =>
        new(id ?? Guid.CreateVersion7(), NotificationType.Admin, NotificationAudience.User, recipientId, senderId,
            title, text, link, now, null)
        {
            BatchId = batchId,
            AuthorEmail = Truncate(authorEmail, AuthorEmailMaxLength),
        };

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim() is var t && t.Length > max ? t[..max] : value.Trim();
}
