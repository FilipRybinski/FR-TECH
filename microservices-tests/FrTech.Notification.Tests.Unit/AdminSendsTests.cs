using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Notification.Application.Abstractions;
using Notification.Application.Commands;
using Notification.Application.Events;
using Notification.Application.Requests;
using Notification.Application.Services;
using Notification.Application.Validators;
using Notification.Core.Configuration;
using Notification.Core.DTO;
using Notification.Core.Entities;
using Notification.Core.Enums;
using Notification.Core.Exceptions;
using Notification.Core.Repositories;

namespace FrTech.Notification.Tests.Unit;

public class AdminSendsTests
{
    private readonly FakeRepository _repository = new();
    private readonly FakePublisher _publisher = new();
    private readonly FakeDirectory _directory = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
    private readonly Guid _admin = Guid.NewGuid();

    private SendDirectBatchHandler BatchHandler => new(_repository, _publisher, _directory,
        new NotificationEmailService(_repository, _publisher, _directory,
            Options.Create(new NotificationConfiguration { FrontendBaseUrl = "https://fr-tech.pl" }), _time,
            NullLogger<NotificationEmailService>.Instance),
        _time, NullLogger<SendDirectBatchHandler>.Instance);

    [Fact]
    public async Task Batch_reaches_known_recipients_reports_unknown_ones_and_counts_emails()
    {
        var anna = _directory.Add("Anna", emails: true);
        var jan = _directory.Add("Jan", emails: false);
        var unknown = Guid.NewGuid();
        _directory.Add("Admin", id: _admin);

        var result = await BatchHandler.HandleAsync(
            new SendDirectBatch(_admin, [anna, unknown, jan, anna], "Przerwa", "Jutro 22:00", null, SendEmail: true), default);

        Assert.Equal(new[] { anna, jan }.Order(), result.Sent.Order());
        Assert.Equal(new DirectBatchFailureDto(unknown, "RECIPIENT_NOT_FOUND"), Assert.Single(result.Failed));
        var batch = Assert.Single(_repository.Batches);
        Assert.Equal((3, 2, 1, "admin@example.com"), (batch.Total, batch.Sent, batch.Failed, batch.CreatedByEmail));
        Assert.Equal(1, _repository.Emailed[batch.Id]);
        Assert.All(_repository.Items, n => Assert.Equal(batch.Id, n.BatchId));
        Assert.Equal(2, _publisher.Published.OfType<NotificationPublished>().Count());
    }

    [Fact]
    public async Task Withdrawing_hides_an_announcement_once_and_tells_every_instance()
    {
        var announcement = NotificationItem.CreateAnnouncement(NotificationType.Update, "v2", "Nowa wersja", null, null, _admin,
            _time.GetUtcNow().UtcDateTime);
        _repository.Items.Add(announcement);
        var handler = new WithdrawAnnouncementHandler(_repository, _publisher, _time, NullLogger<WithdrawAnnouncementHandler>.Instance);

        await handler.HandleAsync(new WithdrawAnnouncement(announcement.Id), default);
        await handler.HandleAsync(new WithdrawAnnouncement(announcement.Id), default);

        Assert.True(announcement.IsWithdrawn);
        Assert.Equal(announcement.Id, Assert.Single(_publisher.Published.OfType<NotificationWithdrawn>()).NotificationId);
    }

    [Fact]
    public async Task A_personal_notification_cannot_be_withdrawn()
    {
        var direct = NotificationItem.CreateDirect(Guid.NewGuid(), "T", "X", null, _admin, _time.GetUtcNow().UtcDateTime);
        _repository.Items.Add(direct);

        await Assert.ThrowsAsync<NotificationNotFoundException>(() =>
            new WithdrawAnnouncementHandler(_repository, _publisher, _time, NullLogger<WithdrawAnnouncementHandler>.Instance)
                .HandleAsync(new WithdrawAnnouncement(direct.Id), default));
        Assert.Throws<InvalidOperationException>(() => direct.Withdraw(DateTime.UtcNow));
    }

    [Fact]
    public void Batch_request_needs_1_to_500_different_recipients()
    {
        var validator = new SendDirectBatchRequestValidator();
        var one = Guid.NewGuid();

        Assert.True(validator.Validate(new SendDirectBatchRequest([one], "T", "X", null)).IsValid);
        Assert.Contains(validator.Validate(new SendDirectBatchRequest([one, one], "T", "X", null)).Errors,
            e => e.ErrorCode == ValidationCodes.DuplicateItems);
        Assert.Contains(validator.Validate(new SendDirectBatchRequest(
                Enumerable.Range(0, 501).Select(_ => Guid.NewGuid()).ToList(), "T", "X", null)).Errors,
            e => e.ErrorCode == ValidationCodes.TooManyItems);
        Assert.False(validator.Validate(new SendDirectBatchRequest([], "T", "X", null)).IsValid);
    }

    private sealed class FakeDirectory : IUserDirectory
    {
        private readonly Dictionary<Guid, DirectoryUser> _users = [];

        public Guid Add(string name, bool emails = true, Guid? id = null)
        {
            var user = new DirectoryUser(id ?? Guid.NewGuid(), $"{name.ToLowerInvariant()}@example.com", emails);
            _users[user.Id] = user;
            return user.Id;
        }

        public Task<DirectoryUser?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(_users.GetValueOrDefault(id));

        public Task<IReadOnlyList<DirectoryUser>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DirectoryUser>>(ids.Where(_users.ContainsKey).Select(id => _users[id]).ToList());

        public Task<string?> CreateUnsubscribeUrlAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<string?>("https://fr-tech.pl/unsubscribe?token=t");
    }

    private sealed class FakePublisher : IIntegrationEventPublisher
    {
        public List<object> Published { get; } = [];

        public Task PublishAsync<T>(T message, CancellationToken cancellationToken) where T : class
        {
            Published.Add(message);
            return Task.CompletedTask;
        }
    }

    /// <summary>Shared with <see cref="InboxTests"/>: the list query is recorded and answered from <see cref="InboxRows"/>.</summary>
    internal sealed class FakeRepository : INotificationRepository
    {
        public List<NotificationItem> Items { get; } = [];
        public List<NotificationView> InboxRows { get; } = [];
        public (Guid UserId, NotificationFilter Filter, bool UnreadOnly, NotificationCursor? Before, int Take)? LastInboxQuery { get; private set; }

        public Task<IReadOnlyList<NotificationView>> GetForUserAsync(Guid userId, NotificationFilter filter, bool unreadOnly,
            NotificationCursor? before, int take, DateTime now, CancellationToken cancellationToken)
        {
            LastInboxQuery = (userId, filter, unreadOnly, before, take);
            return Task.FromResult<IReadOnlyList<NotificationView>>(InboxRows.Take(take).ToList());
        }

        public List<NotificationBatch> Batches { get; } = [];
        public Dictionary<Guid, int> Emailed { get; } = [];
        private readonly HashSet<Guid> _emailedUsers = [];

        public void Add(NotificationItem notification) => Items.Add(notification);
        public void AddBatch(NotificationBatch batch) => Batches.Add(batch);

        public Task SetBatchEmailedAsync(Guid batchId, int emailed, CancellationToken cancellationToken)
        {
            Emailed[batchId] = emailed;
            return Task.CompletedTask;
        }

        public Task<NotificationItem?> GetAnnouncementAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(n => n.Id == id && n.Audience == NotificationAudience.Public));

        public Task<bool> TryClaimEmailSlotAsync(Guid userId, DateTime now, TimeSpan interval, CancellationToken cancellationToken) =>
            Task.FromResult(_emailedUsers.Add(userId));

        public Task SaveChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IReadOnlyList<SentItemDto>> GetSentAsync(string? kind, string? titleContains, DateTime? createdBefore, int take,
            DateTime now, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteUserDataAsync(Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<NotificationView>> GetPublicAsync(int take, DateTime now, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid notificationId, CancellationToken cancellationToken) => Task.FromResult(Items.Any(n => n.Id == notificationId));
        public Task<IReadOnlyList<Guid>> GetVisibleIdsAsync(Guid userId, NotificationFilter filter, bool unreadOnly, DateTime now,
            CancellationToken cancellationToken, int? take = null)
        {
            var query = InScope(userId, now).Where(n => !Deleted.Contains((userId, n.Id)))
                .Where(n => filter switch
                {
                    NotificationFilter.Updates => n.Type == NotificationType.Update,
                    NotificationFilter.Messages => n.Type == NotificationType.Admin,
                    _ => true
                })
                .Where(n => !unreadOnly || !Read.Contains((userId, n.Id)))
                .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Select(n => n.Id);
            return Task.FromResult<IReadOnlyList<Guid>>((take is { } limit ? query.Take(limit) : query).ToList());
        }

        /// <summary>Runs at the start of <c>MarkDeletedAsync</c>, before the atomic part: lets a test overlap two calls.</summary>
        public Func<Task>? BeforeMarkDeleted { get; set; }
        private readonly object _stateLock = new();
        /// <summary>Per-account state, like <c>NotificationState</c>: (user, notification) pairs that were read / deleted.</summary>
        public HashSet<(Guid UserId, Guid NotificationId)> Read { get; } = [];
        public HashSet<(Guid UserId, Guid NotificationId)> Deleted { get; } = [];

        private IEnumerable<NotificationItem> InScope(Guid userId, DateTime now) => Items.Where(n =>
            !n.IsWithdrawn && (n.ExpiresAt is null || n.ExpiresAt > now)
            && (n.Audience == NotificationAudience.Public || n.RecipientId == userId));

        public Task<bool> IsInScopeAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken cancellationToken) =>
            Task.FromResult(InScope(userId, now).Any(n => n.Id == notificationId));

        public Task<bool> IsVisibleAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken cancellationToken) =>
            Task.FromResult(InScope(userId, now).Any(n => n.Id == notificationId && !Deleted.Contains((userId, n.Id))));

        public Task<int> CountUnreadAsync(Guid userId, DateTime now, CancellationToken cancellationToken) =>
            Task.FromResult(InScope(userId, now).Count(n => !Deleted.Contains((userId, n.Id)) && !Read.Contains((userId, n.Id))));

        public Task MarkReadAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds, DateTime at, CancellationToken cancellationToken)
        {
            foreach (var id in notificationIds)
            {
                Read.Add((userId, id));
            }

            return Task.CompletedTask;
        }

        /// <summary>Like the SQL: the change is decided inside one atomic step and only what changed is returned.</summary>
        public async Task<IReadOnlyList<Guid>> MarkDeletedAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds, DateTime at,
            CancellationToken cancellationToken)
        {
            if (BeforeMarkDeleted is { } hook)
            {
                await hook();
            }

            lock (_stateLock)
            {
                return InScope(userId, at).Select(n => n.Id)
                    .Where(id => notificationIds.Contains(id) && Deleted.Add((userId, id))).ToList();
            }
        }

        public Task<IReadOnlyList<Guid>> RestoreAsync(Guid userId, IReadOnlyCollection<Guid> notificationIds, DateTime now,
            CancellationToken cancellationToken)
        {
            lock (_stateLock)
            {
                return Task.FromResult<IReadOnlyList<Guid>>(InScope(userId, now).Select(n => n.Id)
                    .Where(id => notificationIds.Contains(id) && Deleted.Remove((userId, id))).ToList());
            }
        }
        public Task<int> PurgeAsync(DateTime now, DateTime deletedBefore, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}

public class SentHistoryTests
{
    [Fact]
    public async Task Unknown_tab_is_a_validation_error()
    {
        var handler = new global::Notification.Application.Queries.GetSentNotificationsHandler(null!, TimeProvider.System);
        await Assert.ThrowsAsync<global::Notification.Core.Exceptions.InvalidSentTypeException>(() =>
            handler.HandleAsync(new global::Notification.Application.Queries.GetSentNotifications("messages", null, null, null), default));
    }
}
