using Notification.Core.DTO;
using Notification.Core.Entities;
using Notification.Core.Enums;

namespace Notification.Core.Repositories;

/// <summary>
/// Visible to a user = public or addressed to the user, not expired, not deleted by the user.
/// State changes (read, delete, restore) are written at once; <see cref="Add"/> waits for <see cref="SaveChangesAsync"/>,
/// which also stores the outgoing RabbitMQ messages (outbox) in the same transaction.
/// </summary>
public interface INotificationRepository
{
    Task<IReadOnlyList<NotificationView>> GetPublicAsync(int take, DateTime now, CancellationToken cancellationToken);

    /// <summary>
    /// The one list behind the bell and the inbox page: everything visible to the user (updates, announcements and
    /// administrator messages), newest first, so both show the same items and <see cref="CountUnreadAsync"/> counts
    /// exactly the unread ones of it. <paramref name="before"/> is the cursor of the previous page.
    /// </summary>
    Task<IReadOnlyList<NotificationView>> GetForUserAsync(Guid userId, NotificationFilter filter, bool unreadOnly,
        NotificationCursor? before, int take, DateTime now, CancellationToken cancellationToken);

    Task<int> CountUnreadAsync(Guid userId, DateTime now, CancellationToken cancellationToken);

    Task<bool> IsVisibleAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken cancellationToken);

    /// <summary>
    /// True when the notification is meant for the user (public, or addressed to the user) and is neither withdrawn nor
    /// expired, whether or not the user deleted it. A foreign or missing id gives false, so delete and "Cofnij" answer both
    /// with the same 404 and never reveal that a notification of someone else exists.
    /// </summary>
    Task<bool> IsInScopeAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(Guid notificationId, CancellationToken cancellationToken);

    /// <summary>Ids the user sees in the tab, newest first; <paramref name="take"/> caps how many (null = all).</summary>
    Task<IReadOnlyList<Guid>> GetVisibleIdsAsync(Guid userId, NotificationFilter filter, bool unreadOnly,
        DateTime now, CancellationToken cancellationToken, int? take = null);

    /// <summary>Idempotent: an earlier read time is kept.</summary>
    Task MarkReadAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds, DateTime at, CancellationToken cancellationToken);

    /// <summary>
    /// Hides the given notifications for the user. Returns the ids this call actually changed (they were visible a
    /// moment before): decided by the database in the same statement, so two calls at once cannot both report a change.
    /// </summary>
    Task<IReadOnlyList<Guid>> MarkDeletedAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds, DateTime at,
        CancellationToken cancellationToken);

    /// <summary>
    /// Undeletes the given notifications. Returns the ids this call actually brought back (they were deleted), decided
    /// by the database in the same statement.
    /// </summary>
    Task<IReadOnlyList<Guid>> RestoreAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds, DateTime now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Atomically claims the right to e-mail the user: true when no e-mail went out in the last <paramref name="interval"/>.
    /// </summary>
    Task<bool> TryClaimEmailSlotAsync(Guid userId, DateTime now, TimeSpan interval, CancellationToken cancellationToken);

    void Add(NotificationItem notification);

    void AddBatch(NotificationBatch batch);

    Task SetBatchEmailedAsync(Guid batchId, int emailed, CancellationToken cancellationToken);

    /// <summary>A public notification, tracked for <see cref="SaveChangesAsync"/>; null when missing or personal.</summary>
    Task<NotificationItem?> GetAnnouncementAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// "Wysłane": public announcements and admin sends to chosen users, newest first, older than <paramref name="createdBefore"/>.
    /// </summary>
    /// <param name="kind">update | announcement | direct, or null for all.</param>
    /// <param name="titleContains">Case-insensitive part of the title, or null.</param>
    Task<IReadOnlyList<SentItemDto>> GetSentAsync(string? kind, string? titleContains, DateTime? createdBefore, int take,
        DateTime now, CancellationToken cancellationToken);

    /// <summary>Removes what belongs to a removed account: its personal notifications, read states and e-mail throttle.</summary>
    Task DeleteUserDataAsync(Guid userId, CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Removes expired notifications and personal ones the recipient deleted before <paramref name="deletedBefore"/>.</summary>
    Task<int> PurgeAsync(DateTime now, DateTime deletedBefore, CancellationToken cancellationToken);
}
