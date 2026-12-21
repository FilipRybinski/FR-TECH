using Microsoft.Extensions.Logging.Abstractions;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Exceptions;
using PhotoDrop.Core.Storage;

namespace FrTech.PhotoDrop.Tests.Unit;

/// <summary>Background jobs go through all their work in batches, and the upload limit of an hour (MOD-11, MOD-04a).</summary>
public class JobBatchTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task Health_check_visits_every_collection_not_only_the_first_batch()
    {
        var env = new TestEnvironment();
        var events = new List<PhotoEvent>();
        for (var i = 0; i < CheckConnectionsHealthHandler.BatchSize + 1; i++)
        {
            events.Add(await env.CreateEventAsync());
        }

        env.Time.Advance(TimeSpan.FromHours(5));
        await new CheckConnectionsHealthHandler(env.Events, env.Tester, NullLogger<CheckConnectionsHealthHandler>.Instance)
            .HandleAsync(new CheckConnectionsHealth(), None);

        Assert.All(events, e => Assert.Equal(env.Now, e.Storage!.LastTestAt));
    }

    [Fact]
    public async Task Health_check_goes_on_after_a_token_that_cannot_be_read()
    {
        var env = new TestEnvironment();
        await env.CreateEventAsync();
        await env.CreateEventAsync();
        env.Time.Advance(TimeSpan.FromHours(5));
        env.Storage.RefreshThrows = new System.Security.Cryptography.CryptographicException("key");
        var before = env.Storage.Refreshes;

        await new CheckConnectionsHealthHandler(env.Events, env.Tester, NullLogger<CheckConnectionsHealthHandler>.Instance)
            .HandleAsync(new CheckConnectionsHealth(), None);

        Assert.Equal(before + 2, env.Storage.Refreshes);
    }

    [Fact]
    public async Task Photo_summary_reaches_the_last_of_many_waiting_collections()
    {
        var env = new TestEnvironment();
        var handler = new NotifyOwnersHandler(env.Events, env.Notifier, env.Time);
        var count = NotifyOwnersHandler.BatchSize + 1;
        for (var i = 0; i < count; i++)
        {
            (await env.CreateEventAsync()).UploadFinished();
        }

        await handler.HandleAsync(new NotifyOwners(), None);
        Assert.Equal(NotifyOwnersHandler.BatchSize, env.Notifier.Sent.Count);

        await handler.HandleAsync(new NotifyOwners(), None);
        Assert.Equal(count, env.Notifier.Sent.Count);
    }

    [Fact]
    public async Task Recently_notified_collections_do_not_take_the_place_of_a_waiting_one()
    {
        var env = new TestEnvironment();
        var handler = new NotifyOwnersHandler(env.Events, env.Notifier, env.Time);
        var recent = new List<PhotoEvent>();
        for (var i = 0; i < NotifyOwnersHandler.BatchSize + 5; i++)
        {
            var photoEvent = await env.CreateEventAsync();
            photoEvent.UploadFinished();
            recent.Add(photoEvent);
        }

        await handler.HandleAsync(new NotifyOwners(), None);
        await handler.HandleAsync(new NotifyOwners(), None);
        env.Notifier.Sent.Clear();

        // Half an hour later every one of them has new photos again, but their hour has not passed; one fresh collection waits.
        env.Time.Advance(TimeSpan.FromMinutes(30));
        recent.ForEach(e => e.UploadFinished());
        var waiting = await env.CreateEventAsync();
        waiting.UploadFinished();

        await handler.HandleAsync(new NotifyOwners(), None);

        Assert.Single(env.Notifier.Sent);
        Assert.Equal(0, waiting.UnnotifiedUploads);
    }

    [Fact]
    public async Task Token_deletion_goes_in_the_order_of_the_deadline_and_the_rest_waits_for_the_next_run()
    {
        var env = new TestEnvironment();
        var closed = new List<PhotoEvent>();
        for (var i = 0; i < ForgetEndedTokensHandler.BatchSize + 1; i++)
        {
            var photoEvent = await env.CreateEventAsync();
            await new CloseEventHandler(env.EventServices).HandleAsync(new CloseEvent(TestEnvironment.Owner, photoEvent.Id, false), None);
            closed.Add(photoEvent);
            env.Time.Advance(TimeSpan.FromSeconds(1));
        }

        env.Time.Advance(TimeSpan.FromHours(1));
        var handler = new ForgetEndedTokensHandler(env.Events, env.Revoker, env.Time, NullLogger<ForgetEndedTokensHandler>.Instance);
        await handler.HandleAsync(new ForgetEndedTokens(), None);

        Assert.Equal(ForgetEndedTokensHandler.BatchSize, closed.Count(e => !e.Storage!.HasToken));
        Assert.True(closed[^1].Storage!.HasToken);

        await handler.HandleAsync(new ForgetEndedTokens(), None);
        Assert.All(closed, e => Assert.False(e.Storage!.HasToken));
    }

    [Fact]
    public async Task A_token_that_cannot_be_read_does_not_stop_the_tokens_behind_it()
    {
        var env = new TestEnvironment();
        var broken = new PendingConnection(TestEnvironment.Owner, env.Storage.Key, "a@example.com", "subject-broken", new byte[64], "lost-key",
            "drive.file", null, env.Now);
        broken.ChooseFolder(ScriptedStorage.FolderId, "Wesele", null);
        broken.Tested(new ConnectionTestResult(true, env.Now, []));
        env.Connections.Add(broken);
        var first = await env.CreateEventAsync(broken);
        var second = await env.CreateEventAsync(env.Connection(refreshToken: "refresh-ok", subject: "subject-ok"));
        foreach (var photoEvent in new[] { first, second })
        {
            await new CloseEventHandler(env.EventServices).HandleAsync(new CloseEvent(TestEnvironment.Owner, photoEvent.Id, false), None);
            env.Time.Advance(TimeSpan.FromSeconds(1));
        }

        env.Time.Advance(TimeSpan.FromHours(1));
        await new ForgetEndedTokensHandler(env.Events, env.Revoker, env.Time, NullLogger<ForgetEndedTokensHandler>.Instance)
            .HandleAsync(new ForgetEndedTokens(), None);

        Assert.False(first.Storage!.HasToken);
        Assert.False(second.Storage!.HasToken);
        Assert.Equal(["refresh-ok"], env.Storage.Revoked);
    }

    [Fact]
    public async Task The_default_limit_is_10000_uploads_an_hour_per_collection()
    {
        var env = new TestEnvironment();
        Assert.Equal(10_000, env.Configuration.Limits.UploadsPerHourPerEvent);
        env.Configuration.Limits.UploadsPerMinutePerIp = int.MaxValue;
        var photoEvent = await env.CreateEventAsync(perDevice: 10);
        var begin = new BeginGuestUploadHandler(env.Guests, env.RateLimiter, env.Pins, env.Access, env.Cache, env.Options);

        for (var i = 1; i <= 10_000; i++)
        {
            await begin.HandleAsync(new BeginGuestUpload(photoEvent.Code, TestEnvironment.Client,
                new BeginUploadRequest($"IMG_{i}.jpg", "image/jpeg", 3_000_000, Guid.NewGuid(), null, null)), None);
        }

        await Assert.ThrowsAsync<TooManyAttemptsException>(() => begin.HandleAsync(new BeginGuestUpload(photoEvent.Code, TestEnvironment.Client,
            new BeginUploadRequest("IMG_X.jpg", "image/jpeg", 3_000_000, Guid.NewGuid(), null, null)), None));
    }
}
