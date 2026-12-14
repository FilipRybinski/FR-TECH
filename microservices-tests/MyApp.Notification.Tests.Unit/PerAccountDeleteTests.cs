using Microsoft.Extensions.Time.Testing;
using Notification.Application.Abstractions;
using Notification.Application.Commands;
using Notification.Application.Events;
using Notification.Application.Services;
using Notification.Core.Entities;
using Notification.Core.Enums;
using Notification.Core.Exceptions;

namespace MyApp.Notification.Tests.Unit;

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

    private (int Read, int Deleted, int Items) Snapshot() => (_repository.Read.Count, _repository.Deleted.Count, _repository.Items.Count);

    private sealed class RecordingPublisher : IIntegrationEventPublisher
    {
        public List<object> Published { get; } = [];

        public Task PublishAsync<T>(T message, CancellationToken cancellationToken) where T : class
        {
            Published.Add(message);
            return Task.CompletedTask;
        }
    }
}
