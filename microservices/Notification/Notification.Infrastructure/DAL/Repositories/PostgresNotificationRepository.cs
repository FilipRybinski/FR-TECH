using Microsoft.EntityFrameworkCore;
using Notification.Core.DTO;
using Notification.Core.Entities;
using Notification.Core.Enums;
using Notification.Core.Repositories;
using Notification.Infrastructure.DAL.Context;

namespace Notification.Infrastructure.DAL.Repositories;

internal sealed class PostgresNotificationRepository(NotificationDbContext dbContext) : INotificationRepository
{
    public async Task<IReadOnlyList<NotificationView>> GetPublicAsync(int take, DateTime now, CancellationToken cancellationToken) =>
        await dbContext.Notifications
            .AsNoTracking()
            .Where(n => n.Audience == NotificationAudience.Public && n.WithdrawnAt == null && (n.ExpiresAt == null || n.ExpiresAt > now))
            .OrderByDescending(n => n.CreatedAt)
            .Take(take)
            .Select(n => new NotificationView(n.Id, n.Type, n.Audience, n.Title, n.Text, n.Link, n.CreatedAt, false))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<NotificationView>> GetForUserAsync(Guid userId, NotificationFilter filter,
        DateTime? createdBefore, int take, DateTime now, CancellationToken cancellationToken)
    {
        var query = Filter(Visible(userId, now), filter);
        if (createdBefore is { } before)
        {
            query = query.Where(n => n.CreatedAt < before);
        }

        return await query
            .OrderByDescending(n => n.CreatedAt)
            .Take(take)
            .Select(n => new NotificationView(n.Id, n.Type, n.Audience, n.Title, n.Text, n.Link, n.CreatedAt,
                n.States.Any(s => s.UserId == userId && s.ReadAt != null)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<NotificationView>> GetInboxAsync(Guid userId, bool unreadOnly, DateTime? createdBefore,
        int take, DateTime now, CancellationToken cancellationToken)
    {
        // Inbox content = visible AND sent by an administrator (updates and other services' notifications have no
        // Admin type or no sender). Read state is the same NotificationStates row the bell uses.
        var query = Visible(userId, now).Where(n => n.Type == NotificationType.Admin && n.SenderId != null);
        if (unreadOnly)
        {
            query = Unread(query, userId);
        }

        if (createdBefore is { } before)
        {
            query = query.Where(n => n.CreatedAt < before);
        }

        return await query
            .OrderByDescending(n => n.CreatedAt)
            .Take(take)
            .Select(n => new NotificationView(n.Id, n.Type, n.Audience, n.Title, n.Text, n.Link, n.CreatedAt,
                n.States.Any(s => s.UserId == userId && s.ReadAt != null)))
            .ToListAsync(cancellationToken);
    }

    public Task<int> CountUnreadAsync(Guid userId, DateTime now, CancellationToken cancellationToken) =>
        Unread(Visible(userId, now), userId).CountAsync(cancellationToken);

    public Task<bool> IsVisibleAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken cancellationToken) =>
        Visible(userId, now).AnyAsync(n => n.Id == notificationId, cancellationToken);

    public Task<bool> ExistsAsync(Guid notificationId, CancellationToken cancellationToken) =>
        dbContext.Notifications.AnyAsync(n => n.Id == notificationId, cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetVisibleIdsAsync(Guid userId, NotificationFilter filter, bool unreadOnly,
        DateTime now, CancellationToken cancellationToken)
    {
        var query = Filter(Visible(userId, now), filter);
        if (unreadOnly)
        {
            query = Unread(query, userId);
        }

        return await query.OrderByDescending(n => n.CreatedAt).Select(n => n.Id).ToListAsync(cancellationToken);
    }

    public async Task MarkReadAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds, DateTime at,
        CancellationToken cancellationToken)
    {
        if (notificationIds.Count == 0)
        {
            return;
        }

        // Upsert: a public notification has no state row until the user touches it. Concurrent clicks
        // from two tabs meet in ON CONFLICT instead of failing on the primary key.
        var ids = notificationIds.ToArray();
        await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO "NotificationStates" ("UserId", "NotificationId", "ReadAt", "DeletedAt")
            SELECT {userId}, id, {at}, NULL FROM unnest({ids}) AS id
            ON CONFLICT ("UserId", "NotificationId")
            DO UPDATE SET "ReadAt" = COALESCE("NotificationStates"."ReadAt", EXCLUDED."ReadAt")
            """, cancellationToken);
    }

    public async Task MarkDeletedAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds, DateTime at,
        CancellationToken cancellationToken)
    {
        if (notificationIds.Count == 0)
        {
            return;
        }

        var ids = notificationIds.ToArray();
        await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO "NotificationStates" ("UserId", "NotificationId", "ReadAt", "DeletedAt")
            SELECT {userId}, id, NULL, {at} FROM unnest({ids}) AS id
            ON CONFLICT ("UserId", "NotificationId")
            DO UPDATE SET "DeletedAt" = COALESCE("NotificationStates"."DeletedAt", EXCLUDED."DeletedAt")
            """, cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> RestoreAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds,
        CancellationToken cancellationToken)
    {
        if (notificationIds.Count == 0)
        {
            return [];
        }

        var deleted = dbContext.NotificationStates
            .Where(s => s.UserId == userId && notificationIds.Contains(s.NotificationId) && s.DeletedAt != null);

        var ids = await deleted.Select(s => s.NotificationId).ToListAsync(cancellationToken);
        if (ids.Count > 0)
        {
            await dbContext.NotificationStates
                .Where(s => s.UserId == userId && ids.Contains(s.NotificationId))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.DeletedAt, (DateTime?)null), cancellationToken);
        }

        return ids;
    }

    public async Task<bool> TryClaimEmailSlotAsync(Guid userId, DateTime now, TimeSpan interval,
        CancellationToken cancellationToken)
    {
        // Insert or move LastSentAt forward only when the previous e-mail is older than the interval;
        // 0 affected rows = throttled. Atomic, so two notifications at once cannot both send an e-mail.
        var threshold = now - interval;
        var affected = await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO "NotificationEmailThrottles" ("UserId", "LastSentAt") VALUES ({userId}, {now})
            ON CONFLICT ("UserId") DO UPDATE SET "LastSentAt" = EXCLUDED."LastSentAt"
            WHERE "NotificationEmailThrottles"."LastSentAt" <= {threshold}
            """, cancellationToken);
        return affected > 0;
    }

    public void Add(NotificationItem notification) => dbContext.Notifications.Add(notification);

    public void AddBatch(NotificationBatch batch) => dbContext.NotificationBatches.Add(batch);

    public Task SetBatchEmailedAsync(Guid batchId, int emailed, CancellationToken cancellationToken) =>
        dbContext.NotificationBatches
            .Where(b => b.Id == batchId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.Emailed, emailed), cancellationToken);

    public Task<NotificationItem?> GetAnnouncementAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Notifications.SingleOrDefaultAsync(n => n.Id == id && n.Audience == NotificationAudience.Public, cancellationToken);

    public async Task<IReadOnlyList<SentItemDto>> GetSentAsync(string? kind, string? titleContains, DateTime? createdBefore,
        int take, DateTime now, CancellationToken cancellationToken)
    {
        // Two sources with the same order; each gives at most `take` rows, merged here (keyset on CreatedAt).
        var pattern = titleContains is null ? null : $"%{EscapeLike(titleContains)}%";
        var result = new List<SentItemDto>();

        if (kind is null or "update" or "announcement")
        {
            var announcements = dbContext.Notifications.AsNoTracking().Where(n => n.Audience == NotificationAudience.Public);
            if (kind == "update") announcements = announcements.Where(n => n.Type == NotificationType.Update);
            if (kind == "announcement") announcements = announcements.Where(n => n.Type == NotificationType.Admin);
            if (createdBefore is { } before) announcements = announcements.Where(n => n.CreatedAt < before);
            if (pattern is not null) announcements = announcements.Where(n => EF.Functions.ILike(n.Title, pattern, "\\"));

            var rows = await announcements
                .OrderByDescending(n => n.CreatedAt)
                .Take(take)
                .Select(n => new { n.Id, n.Type, n.Title, n.CreatedAt, n.SenderId, n.AuthorName, n.ExpiresAt, n.WithdrawnAt })
                .ToListAsync(cancellationToken);

            result.AddRange(rows.Select(n => new SentItemDto(
                n.Id,
                n.Type == NotificationType.Update ? "update" : "announcement",
                n.Title,
                AsUtc(n.CreatedAt),
                n.SenderId is { } senderId ? new AuthorDto(senderId, n.AuthorName ?? string.Empty) : null,
                "everyone",
                null,
                n.ExpiresAt is { } expiresAt ? AsUtc(expiresAt) : null,
                n.WithdrawnAt is not null,
                n.WithdrawnAt is not null ? "withdrawn" : n.ExpiresAt is { } end && end <= now ? "expired" : "active")));
        }

        if (kind is null or "direct")
        {
            var batches = dbContext.NotificationBatches.AsNoTracking();
            if (createdBefore is { } before) batches = batches.Where(b => b.CreatedAt < before);
            if (pattern is not null) batches = batches.Where(b => EF.Functions.ILike(b.Title, pattern, "\\"));

            var rows = await batches.OrderByDescending(b => b.CreatedAt).Take(take).ToListAsync(cancellationToken);
            result.AddRange(rows.Select(b => new SentItemDto(
                b.Id,
                "direct",
                b.Title,
                AsUtc(b.CreatedAt),
                new AuthorDto(b.CreatedById, b.CreatedByName ?? string.Empty),
                "users",
                new SentRecipientsDto(b.Total, b.Sent, b.Failed, b.Emailed),
                null,
                false,
                b.Failed == 0 ? "sent" : b.Sent == 0 ? "failed" : "partial")));
        }

        return result.OrderByDescending(i => i.CreatedAt).Take(take).ToList();
    }

    public async Task DeleteUserDataAsync(Guid userId, CancellationToken cancellationToken)
    {
        // States of the user's personal notifications go with them (cascade); then the user's states of public ones.
        await dbContext.Notifications
            .Where(n => n.Audience == NotificationAudience.User && n.RecipientId == userId)
            .ExecuteDeleteAsync(cancellationToken);
        await dbContext.NotificationStates.Where(s => s.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await dbContext.NotificationEmailThrottles.Where(t => t.UserId == userId).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>% and _ typed by the administrator are searched for literally (escape character: backslash).</summary>
    private static string EscapeLike(string text) =>
        text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);

    public async Task<int> PurgeAsync(DateTime now, DateTime deletedBefore, CancellationToken cancellationToken)
    {
        // States go with their notification (ON DELETE CASCADE).
        var expired = await dbContext.Notifications
            .Where(n => n.ExpiresAt != null && n.ExpiresAt <= now)
            .ExecuteDeleteAsync(cancellationToken);

        // A public notification stays: its "deleted" states keep it hidden for the users who removed it.
        var deleted = await dbContext.Notifications
            .Where(n => n.Audience == NotificationAudience.User
                        && n.States.Any(s => s.UserId == n.RecipientId && s.DeletedAt != null && s.DeletedAt < deletedBefore))
            .ExecuteDeleteAsync(cancellationToken);

        return expired + deleted;
    }

    private IQueryable<NotificationItem> Visible(Guid userId, DateTime now) =>
        dbContext.Notifications
            .AsNoTracking()
            .Where(n => (n.Audience == NotificationAudience.Public || n.RecipientId == userId)
                        && n.WithdrawnAt == null
                        && (n.ExpiresAt == null || n.ExpiresAt > now)
                        && !n.States.Any(s => s.UserId == userId && s.DeletedAt != null));

    private static IQueryable<NotificationItem> Unread(IQueryable<NotificationItem> query, Guid userId) =>
        query.Where(n => !n.States.Any(s => s.UserId == userId && s.ReadAt != null));

    private static IQueryable<NotificationItem> Filter(IQueryable<NotificationItem> query, NotificationFilter filter) =>
        filter switch
        {
            NotificationFilter.Updates => query.Where(n => n.Type == NotificationType.Update),
            NotificationFilter.Messages => query.Where(n => n.Type == NotificationType.Admin),
            _ => query
        };
}
