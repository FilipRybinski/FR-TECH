using Microsoft.Extensions.Logging.Abstractions;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Exceptions;
using PhotoDrop.Core.Storage;

namespace FrTech.PhotoDrop.Tests.Unit;

public class EventLifecycleTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task Create_without_passed_test_is_refused_with_CONNECTION_NOT_TESTED()
    {
        var env = new TestEnvironment();
        var untested = env.Connection(tested: false);

        var error = await Assert.ThrowsAsync<ConnectionNotTestedException>(() => env.CreateEventAsync(untested));

        Assert.Equal(409, error.StatusCode);
        Assert.Empty(env.Events.Items);
        Assert.Single(env.Connections.Items);
    }

    [Fact]
    public async Task Create_moves_the_token_from_the_wizard_connection_to_the_event()
    {
        var env = new TestEnvironment();
        var connection = env.Connection();

        var photoEvent = await env.CreateEventAsync(connection);

        Assert.Empty(env.Connections.Items);
        Assert.Equal(EventStatus.Active, photoEvent.Status);
        Assert.NotNull(photoEvent.Storage);
        Assert.True(photoEvent.Storage.HasToken);
        Assert.Equal(StorageStatus.Active, photoEvent.Storage.Status);
        Assert.Equal(ScriptedStorage.FolderId, photoEvent.Storage.FolderId);
        Assert.Matches("^[0-9A-HJKMNP-TV-Z]{10}$", photoEvent.Code);
    }

    [Fact]
    public async Task Create_with_closing_time_in_the_past_is_refused()
    {
        var env = new TestEnvironment();
        await Assert.ThrowsAsync<ClosesAtInPastException>(() => env.CreateEventAsync(closesAt: env.Now.AddMinutes(-1)));
    }

    [Fact]
    public async Task Close_ends_the_storage_and_keeps_the_token_for_30_minutes()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();

        var dto = await new CloseEventHandler(env.EventServices).HandleAsync(new CloseEvent(TestEnvironment.Owner, photoEvent.Id, false), None);

        Assert.Equal("closed", dto.Status);
        Assert.Equal(StorageStatus.Ended, photoEvent.Storage!.Status);
        Assert.True(photoEvent.Storage.HasToken);
        Assert.Equal(env.Now.AddMinutes(30), photoEvent.Storage.RevokeAfter);
    }

    [Fact]
    public async Task Close_twice_archive_restore_and_edit_of_archived_follow_the_state_machine()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var close = new CloseEventHandler(env.EventServices);
        await close.HandleAsync(new CloseEvent(TestEnvironment.Owner, photoEvent.Id, false), None);

        var twice = await Assert.ThrowsAsync<InvalidEventStateException>(() =>
            close.HandleAsync(new CloseEvent(TestEnvironment.Owner, photoEvent.Id, false), None));
        Assert.Equal(409, twice.StatusCode);

        await new ArchiveEventHandler(env.EventServices).HandleAsync(new ArchiveEvent(TestEnvironment.Owner, photoEvent.Id), None);
        Assert.Equal(EventStatus.Archived, photoEvent.Status);

        var update = new UpdateEventHandler(env.EventServices);
        await Assert.ThrowsAsync<EventArchivedException>(() => update.HandleAsync(new UpdateEvent(TestEnvironment.Owner, photoEvent.Id,
            new UpdatePhotoEventRequest("Nowa", null, null, null, new EventRulesRequest(null, "optional", null, false, null, true))), None));
        await Assert.ThrowsAsync<EventArchivedException>(() =>
            new RotateCodeHandler(env.EventServices).HandleAsync(new RotateCode(TestEnvironment.Owner, photoEvent.Id), None));

        await new RestoreEventHandler(env.EventServices).HandleAsync(new RestoreEvent(TestEnvironment.Owner, photoEvent.Id), None);
        Assert.Equal(EventStatus.Closed, photoEvent.Status);
    }

    [Fact]
    public async Task Reopen_needs_a_new_tested_connection()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        await new CloseEventHandler(env.EventServices).HandleAsync(new CloseEvent(TestEnvironment.Owner, photoEvent.Id, false), None);
        var reopen = new ReopenEventHandler(env.EventServices, env.Pending, env.Connections, env.Revoker);

        var untested = env.Connection(tested: false, refreshToken: "refresh-2");
        await Assert.ThrowsAsync<ConnectionNotTestedException>(() =>
            reopen.HandleAsync(new ReopenEvent(TestEnvironment.Owner, photoEvent.Id, untested.Id, null), None));
        Assert.Equal(EventStatus.Closed, photoEvent.Status);

        var tested = env.Connection(refreshToken: "refresh-3");
        var dto = await reopen.HandleAsync(new ReopenEvent(TestEnvironment.Owner, photoEvent.Id, tested.Id, null), None);

        Assert.Equal("active", dto.Status);
        Assert.Equal(StorageStatus.Active, photoEvent.Storage!.Status);
        Assert.Null(photoEvent.Storage.RevokeAfter);
        Assert.Equal("refresh-3", env.Protector.Unprotect(photoEvent.Storage.EncryptedRefreshToken!, photoEvent.Storage.KeyId));
    }

    [Fact]
    public async Task Rotate_code_changes_the_guest_link()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var oldCode = photoEvent.Code;

        var dto = await new RotateCodeHandler(env.EventServices).HandleAsync(new RotateCode(TestEnvironment.Owner, photoEvent.Id), None);

        Assert.NotEqual(oldCode, photoEvent.Code);
        Assert.EndsWith("/e/" + photoEvent.Code, dto.GuestUrl);
        await Assert.ThrowsAsync<EventNotFoundException>(() => env.Guests.FindAsync(oldCode, TestEnvironment.Client, None));
    }

    [Fact]
    public async Task Another_users_event_is_not_found()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();

        await Assert.ThrowsAsync<EventNotFoundException>(() =>
            new GetEventHandler(env.EventServices).HandleAsync(new GetEvent(Guid.NewGuid(), photoEvent.Id), None));
    }

    [Fact]
    public async Task Auto_close_closes_due_events_and_tells_the_owner()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddHours(1));
        var handler = new AutoCloseEventsHandler(env.Events, env.Notifier, env.Cache, env.Time);

        await handler.HandleAsync(new AutoCloseEvents(), None);
        Assert.Equal(EventStatus.Active, photoEvent.Status);

        env.Time.Advance(TimeSpan.FromHours(1));
        await handler.HandleAsync(new AutoCloseEvents(), None);

        Assert.Equal(EventStatus.Closed, photoEvent.Status);
        Assert.Equal(StorageStatus.Ended, photoEvent.Storage!.Status);
        Assert.Single(env.Notifier.Sent);
    }

    [Fact]
    public async Task Hourly_photo_notification_is_sent_at_most_once_an_hour()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var handler = new NotifyOwnersHandler(env.Events, env.Notifier, env.Time);
        photoEvent.UploadFinished();
        photoEvent.UploadFinished();

        await handler.HandleAsync(new NotifyOwners(), None);
        Assert.Single(env.Notifier.Sent);
        Assert.Contains("2", env.Notifier.Sent[0].Text);

        photoEvent.UploadFinished();
        env.Time.Advance(TimeSpan.FromMinutes(30));
        await handler.HandleAsync(new NotifyOwners(), None);
        Assert.Single(env.Notifier.Sent);

        env.Time.Advance(TimeSpan.FromMinutes(31));
        await handler.HandleAsync(new NotifyOwners(), None);
        Assert.Equal(2, env.Notifier.Sent.Count);
    }

    [Fact]
    public async Task Lost_cloud_is_reported_once()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        photoEvent.Storage!.Failed("TOKEN_INVALID");
        var handler = new NotifyOwnersHandler(env.Events, env.Notifier, env.Time);

        await handler.HandleAsync(new NotifyOwners(), None);
        await handler.HandleAsync(new NotifyOwners(), None);

        Assert.Single(env.Notifier.Sent);
    }

    [Fact]
    public async Task Daily_health_check_marks_a_broken_connection()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        env.Storage.RefreshFails = true;

        await new CheckConnectionsHealthHandler(env.Events, env.Tester, NullLogger<CheckConnectionsHealthHandler>.Instance)
            .HandleAsync(new CheckConnectionsHealth(), None);

        Assert.Equal(StorageStatus.Error, photoEvent.Storage!.Status);
        Assert.Equal("TOKEN_INVALID", photoEvent.Storage.LastError);
        Assert.False(photoEvent.Storage.LastTestOk);
    }

    [Fact]
    public void Entity_rules_cover_reopen_with_past_date_and_closing_states()
    {
        var connection = new TestEnvironment().Connection();
        var now = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        var photoEvent = new PhotoEvent(TestEnvironment.Owner, "x", null, null, null, "ABCDEFGHJK",
            new EventRules(null, GuestNameMode.Optional, null, false, null, true), now);
        photoEvent.AttachStorage(new EventStorage(photoEvent.Id, connection, now));

        Assert.Throws<InvalidEventStateException>(() => photoEvent.Reopen(null, now));
        Assert.Throws<InvalidEventStateException>(() => photoEvent.Restore(now));
        photoEvent.Close(archive: true, now);
        Assert.Equal(EventStatus.Archived, photoEvent.Status);
        Assert.Throws<InvalidEventStateException>(() => photoEvent.Reopen(null, now));
        photoEvent.Restore(now);
        Assert.Throws<ClosesAtInPastException>(() => photoEvent.Reopen(now.AddMinutes(-5), now));
    }
}
