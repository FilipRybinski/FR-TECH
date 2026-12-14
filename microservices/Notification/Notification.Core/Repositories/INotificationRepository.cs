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

    /// <summary>Newest first; <paramref name="createdBefore"/> is the cursor of the previous page.</summary>
    Task<IReadOnlyList<NotificationView>> GetForUserAsync(Guid userId, NotificationFilter filter,
        DateTime? createdBefore, int take, DateTime now, CancellationToken cancellationToken);

    /// <summary>
    /// The inbox: visible notifications sent by an administrator (type Admin, a sender is set), newest first;
    /// <paramref name="createdBefore"/> is the cursor of the previous page.
    /// </summary>
    Task<IReadOnlyList<NotificationView>> GetInboxAsync(Guid userId, bool unreadOnly, DateTime? createdBefore,
        int take, DateTime now, CancellationToken cancellationToken);

    Task<int> CountUnreadAsync(Guid userId, DateTime now, CancellationToken cancellationToken);

    Task<bool> IsVisibleAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(Guid notificationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> GetVisibleIdsAsync(Guid userId, NotificationFilter filter, bool unreadOnly,
        DateTime now, CancellationToken cancellationToken);

    /// <summary>Idempotent: an earlier read time is kept.</summary>
    Task MarkReadAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds, DateTime at, CancellationToken cancellationToken);

    Task MarkDeletedAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds, DateTime at, CancellationToken cancellationToken);

    /// <summary>Undeletes the given notifications; returns the ids that were deleted and are visible again.</summary>
    Task<IReadOnlyList<Guid>> RestoreAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds, CancellationToken cancellationToken);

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
