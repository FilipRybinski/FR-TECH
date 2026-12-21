using Microsoft.Extensions.Time.Testing;
using Notification.Application.Abstractions;
using Notification.Application.Commands;
using Notification.Application.Events;
using Notification.Application.Services;
using Notification.Core.Entities;
using Notification.Core.Enums;
using Notification.Core.Exceptions;

namespace FrTech.Notification.Tests.Unit;

/// <summary>
/// Hiding a notification (trash icon) and bringing it back ("Cofnij") works for one account only: a public
/// announcement stays for everybody else, a foreign or missing id gives the same 404 and changes nothing.
/// </summary>
public class PerAccountDeleteTests
{
    private readonly AdminSendsTests.FakeRepository _repository = new();
    private readonly RecordingPublisher _publisher = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly Guid _anna = Guid.NewGuid();
    private readonly Guid _jan = Guid.NewGuid();
    private readonly Guid _admin = Guid.NewGuid();

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private StateChangeNotifier Notifier => new(_repository, _publisher, _time);
    private DeleteNotificationHandler Delete => new(_repository, Notifier, _time);
    private RestoreNotificationHandler Restore => new(_repository, Notifier, _time);
    private MarkAsReadHandler MarkRead => new(_repository, Notifier, _time);

    private NotificationItem Announcement()
    {
        var item = NotificationItem.CreateAnnouncement(NotificationType.Update, "v2", "Nowa wersja", null, null, _admin, Now);
        _repository.Items.Add(item);
        return item;
    }

    private NotificationItem Message(Guid recipient)
    {
        var item = NotificationItem.CreateDirect(recipient, "Wiadomosc", "Tresc", null, _admin, Now);
        _repository.Items.Add(item);
        return item;
    }

    private int Unread(Guid user) => _repository.CountUnreadAsync(user, Now, default).Result;

    [Fact]
    public async Task Deleting_a_public_announcement_hides_it_for_that_account_only()
    {
        var announcement = Announcement();

        await Delete.HandleAsync(new DeleteNotification(_anna, announcement.Id), default);

        Assert.False(await _repository.IsVisibleAsync(_anna, announcement.Id, Now, default));
        Assert.True(await _repository.IsVisibleAsync(_jan, announcement.Id, Now, default));
        Assert.Equal((0, 1), (Unread(_anna), Unread(_jan)));
        Assert.DoesNotContain(_repository.Deleted, d => d.UserId == _jan);
        var change = Assert.Single(_publisher.Published.OfType<NotificationStateChanged>());
        Assert.Equal(_anna, change.UserId);
        Assert.Equal(NotificationStateActions.Deleted, change.Change.Action);
    }

    [Fact]
    public async Task An_admin_message_addressed_to_the_account_is_hidden_the_same_way()
    {
        var message = Message(_anna);

        await Delete.HandleAsync(new DeleteNotification(_anna, message.Id), default);

        Assert.False(await _repository.IsVisibleAsync(_anna, message.Id, Now, default));
        Assert.Equal(0, Unread(_anna));
        // The row itself stays (the administrator's "Wysłane" list is unchanged).
        Assert.Contains(message, _repository.Items);
    }

    [Fact]
    public async Task Deleting_an_unread_item_lowers_the_counter_and_undo_brings_it_back()
    {
        var announcement = Announcement();
        Message(_anna);
        Assert.Equal(2, Unread(_anna));

        await Delete.HandleAsync(new DeleteNotification(_anna, announcement.Id), default);
        Assert.Equal(1, Unread(_anna));

        await Restore.HandleAsync(new RestoreNotification(_anna, announcement.Id), default);
        Assert.Equal(2, Unread(_anna));
        Assert.True(await _repository.IsVisibleAsync(_anna, announcement.Id, Now, default));
    }

    [Fact]
    public async Task Deleting_a_read_item_does_not_touch_the_unread_counter()
    {
        var announcement = Announcement();
        await MarkRead.HandleAsync(new MarkAsRead(_anna, announcement.Id), default);
        Assert.Equal(0, Unread(_anna));

        await Delete.HandleAsync(new DeleteNotification(_anna, announcement.Id), default);

        Assert.Equal(0, Unread(_anna));
    }

    [Fact]
    public async Task Delete_is_idempotent_and_tells_the_other_tabs_once()
    {
        var announcement = Announcement();

        await Delete.HandleAsync(new DeleteNotification(_anna, announcement.Id), default);
        await Delete.HandleAsync(new DeleteNotification(_anna, announcement.Id), default);

        Assert.Single(_publisher.Published.OfType<NotificationStateChanged>());
        Assert.Single(_repository.Deleted);
    }

    [Fact]
    public async Task Restore_is_idempotent_and_silent_when_nothing_was_deleted()
    {
        var announcement = Announcement();

        await Restore.HandleAsync(new RestoreNotification(_anna, announcement.Id), default);

        Assert.Empty(_publisher.Published);
        Assert.Empty(_repository.Deleted);
    }

    [Fact]
    public async Task Restoring_tells_the_other_tabs()
    {
        var announcement = Announcement();
        await Delete.HandleAsync(new DeleteNotification(_anna, announcement.Id), default);

        await Restore.HandleAsync(new RestoreNotification(_anna, announcement.Id), default);

        var last = _publisher.Published.OfType<NotificationStateChanged>().Last();
        Assert.Equal(NotificationStateActions.Restored, last.Change.Action);
        Assert.Equal([announcement.Id], last.Change.Ids);
    }

    [Fact]
    public async Task Another_accounts_personal_message_and_a_missing_id_give_the_same_404_and_change_nothing()
    {
        var foreign = Message(_jan);
        var missing = Guid.NewGuid();
        var before = Snapshot();

        foreach (var id in new[] { foreign.Id, missing })
        {
            var onDelete = await Assert.ThrowsAsync<NotificationNotFoundException>(() =>
                Delete.HandleAsync(new DeleteNotification(_anna, id), default));
            var onRestore = await Assert.ThrowsAsync<NotificationNotFoundException>(() =>
                Restore.HandleAsync(new RestoreNotification(_anna, id), default));
            var onRead = await Assert.ThrowsAsync<NotificationNotFoundException>(() =>
                MarkRead.HandleAsync(new MarkAsRead(_anna, id), default));
            Assert.All(new[] { onDelete, onRestore, onRead }, e => Assert.Equal((404, "NOT_FOUND"), (e.StatusCode, e.Code)));
        }

        Assert.Equal(before, Snapshot());
        Assert.Empty(_publisher.Published);
        Assert.True(await _repository.IsVisibleAsync(_jan, foreign.Id, Now, default));
    }

    [Fact]
    public async Task A_withdrawn_or_expired_announcement_cannot_be_deleted_or_restored()
    {
        var withdrawn = Announcement();
        withdrawn.Withdraw(Now);
        var expired = NotificationItem.CreateAnnouncement(NotificationType.Admin, "Old", "Text", null, Now.AddMinutes(-1), _admin,
            Now.AddDays(-1));
        _repository.Items.Add(expired);

        foreach (var id in new[] { withdrawn.Id, expired.Id })
        {
            await Assert.ThrowsAsync<NotificationNotFoundException>(() => Delete.HandleAsync(new DeleteNotification(_anna, id), default));
            await Assert.ThrowsAsync<NotificationNotFoundException>(() => Restore.HandleAsync(new RestoreNotification(_anna, id), default));
        }

        Assert.Empty(_repository.Deleted);
    }

    [Fact]
    public async Task Reading_a_shared_announcement_changes_only_the_readers_state()
    {
        var announcement = Announcement();

        await MarkRead.HandleAsync(new MarkAsRead(_anna, announcement.Id), default);

        Assert.Equal((0, 1), (Unread(_anna), Unread(_jan)));
        Assert.Equal([(_anna, announcement.Id)], _repository.Read.ToList());
    }

    [Fact]
    public async Task Two_deletes_at_once_send_one_state_change_decided_by_the_store()
    {
        var announcement = Announcement();
        var firstIsInside = new TaskCompletionSource();
        var releaseFirst = new TaskCompletionSource();
        var calls = 0;
        _repository.BeforeMarkDeleted = async () =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                firstIsInside.SetResult();
                await releaseFirst.Task;
            }
        };

        // The first call is stopped right before it writes; the second call goes through completely; then the first
        // continues. Both saw the notification as visible, but only one of them changes it.
        var first = Delete.HandleAsync(new DeleteNotification(_anna, announcement.Id), default);
        await firstIsInside.Task;
        await Delete.HandleAsync(new DeleteNotification(_anna, announcement.Id), default);
        releaseFirst.SetResult();
        await first;

        var change = Assert.Single(_publisher.Published.OfType<NotificationStateChanged>());
        Assert.Equal([announcement.Id], change.Change.Ids);
        Assert.Single(_repository.Deleted);
    }

    [Fact]
    public async Task Two_restores_at_once_send_one_state_change()
    {
        var announcement = Announcement();
        await Delete.HandleAsync(new DeleteNotification(_anna, announcement.Id), default);
        _publisher.Published.Clear();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => Restore.HandleAsync(new RestoreNotification(_anna, announcement.Id), default))));

        var change = Assert.Single(_publisher.Published.OfType<NotificationStateChanged>());
        Assert.Equal(NotificationStateActions.Restored, change.Change.Action);
        Assert.Empty(_repository.Deleted);
    }

    [Fact]
    public async Task Eight_parallel_deletes_send_one_state_change()
    {
        var announcement = Announcement();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => Delete.HandleAsync(new DeleteNotification(_anna, announcement.Id), default))));

        Assert.Single(_publisher.Published.OfType<NotificationStateChanged>());
    }

    private DeleteAllNotificationsHandler DeleteAll => new(_repository, Notifier, _time);
    private RestoreNotificationsHandler RestoreMany => new(_repository, Notifier, _time);

    [Fact]
    public async Task Bulk_restore_leaves_hidden_announcements_that_became_withdrawn_or_expired()
    {
        var withdrawn = Announcement();
        var expired = NotificationItem.CreateAnnouncement(NotificationType.Admin, "Ending", "Text", null,
            Now.AddMinutes(1), _admin, Now);
        _repository.Items.Add(expired);
        var hidden = await DeleteAll.HandleAsync(new DeleteAllNotifications(_anna, NotificationFilter.All), default);
        withdrawn.Withdraw(Now);
        _time.Advance(TimeSpan.FromMinutes(2));
        _publisher.Published.Clear();

        var restored = await RestoreMany.HandleAsync(new RestoreNotifications(_anna, hidden.DeletedIds), default);

        Assert.Empty(restored.RestoredIds);
        Assert.Equal(2, _repository.Deleted.Count);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task Delete_all_hides_at_most_500_newest_per_call_and_the_answer_fits_one_undo()
    {
        for (var i = 0; i < Limits.MaxBulkIds + 1; i++)
        {
            _repository.Items.Add(NotificationItem.CreateDirect(_anna, $"M{i}", "t", null, _admin, Now.AddSeconds(-i)));
        }

        var first = await DeleteAll.HandleAsync(new DeleteAllNotifications(_anna, NotificationFilter.All), default);

        Assert.Equal(Limits.MaxBulkIds, first.DeletedIds.Count);
        Assert.Equal(1, Unread(_anna));
        var oldest = _repository.Items.OrderBy(n => n.CreatedAt).First();
        Assert.DoesNotContain(oldest.Id, first.DeletedIds);
        var change = Assert.Single(_publisher.Published.OfType<NotificationStateChanged>());
        Assert.Equal(Limits.MaxBulkIds, change.Change.Ids.Count);

        var second = await DeleteAll.HandleAsync(new DeleteAllNotifications(_anna, NotificationFilter.All), default);
        Assert.Equal([oldest.Id], second.DeletedIds);

        // "Cofnij" accepts exactly what one delete call returns.
        var restored = await RestoreMany.HandleAsync(new RestoreNotifications(_anna, first.DeletedIds), default);
        Assert.Equal(Limits.MaxBulkIds, restored.RestoredIds.Count);
    }

    [Fact]
    public async Task Delete_all_tells_nobody_when_there_is_nothing_left_to_hide()
    {
        Message(_anna);
        await DeleteAll.HandleAsync(new DeleteAllNotifications(_anna, NotificationFilter.All), default);
        _publisher.Published.Clear();

        var again = await DeleteAll.HandleAsync(new DeleteAllNotifications(_anna, NotificationFilter.All), default);

        Assert.Empty(again.DeletedIds);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public void Undo_request_with_more_than_500_ids_is_rejected_and_500_is_accepted()
    {
        var validator = new global::Notification.Application.Validators.RestoreNotificationsRequestValidator();
        var ids = (int count) => Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();

        Assert.True(validator.Validate(new global::Notification.Application.Requests.RestoreNotificationsRequest(ids(Limits.MaxBulkIds))).IsValid);
        Assert.False(validator.Validate(new global::Notification.Application.Requests.RestoreNotificationsRequest(ids(Limits.MaxBulkIds + 1))).IsValid);
    }

    private (int Read, int Deleted, int Items) Snapshot() => (_repository.Read.Count, _repository.Deleted.Count, _repository.Items.Count);

    private sealed class RecordingPublisher : IIntegrationEventPublisher
    {
        public List<object> Published { get; } = [];

        public Task PublishAsync<T>(T message, CancellationToken cancellationToken) where T : class
        {
            lock (Published)
            {
                Published.Add(message);
            }

            return Task.CompletedTask;
        }
    }
}
