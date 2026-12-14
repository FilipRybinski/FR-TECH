using Shared.Core.Exceptions;
using System.Text.Json;
using Grpc.Core;
using InternalClient.Grpc;
using InternalClient.Grpc.Identity;
using InternalClient.Tokens;
using Mailer.Contracts;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Exceptions;
using PhotoDrop.Infrastructure.Messaging;

namespace MyApp.PhotoDrop.Tests.Unit;

/// <summary>The e-mail reminder 24 h before the end of a collection (contract "Przypomnienie o Końcu Zbiórki").</summary>
public class EndReminderTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TimeSpan Lead = TimeSpan.FromHours(24);

    private static SetEndReminderHandler SetHandler(TestEnvironment env) => new(env.EventServices);

    private static Task<PhotoEventDto> SetAsync(TestEnvironment env, PhotoEvent photoEvent, bool enabled, Guid? user = null) =>
        SetHandler(env).HandleAsync(new SetEndReminder(user ?? TestEnvironment.Owner, photoEvent.Id, enabled), None);

    private static SendEndRemindersHandler Job(TestEnvironment env, RecordingEndReminderSender sender) =>
        new(env.Events, sender, env.Options, env.Time, NullLogger<SendEndRemindersHandler>.Instance);

    // ---- U1–U5: switching it on and off

    [Fact]
    public async Task U1_enabling_an_active_collection_with_a_future_end_schedules_it_24h_before()
    {
        var env = new TestEnvironment();
        var closesAt = env.Now.AddDays(3);
        var photoEvent = await env.CreateEventAsync(closesAt: closesAt);
        Assert.Equal(new EndReminderDto(false, "off", null, null), (await SetAsync(env, photoEvent, false)).EndReminder);

        var dto = await SetAsync(env, photoEvent, true);

        Assert.Equal(new EndReminderDto(true, "scheduled", closesAt - Lead, null), dto.EndReminder);
        Assert.True(photoEvent.EndReminderEnabled);
    }

    [Fact]
    public async Task U1b_a_new_collection_has_the_reminder_off()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddDays(3));

        Assert.False(photoEvent.EndReminderEnabled);
        Assert.Null(photoEvent.EndReminderSentAt);
    }

    [Fact]
    public async Task U2_enabling_without_an_end_date_or_with_one_in_the_past_is_END_REMINDER_UNAVAILABLE()
    {
        var env = new TestEnvironment();
        var withoutEnd = await env.CreateEventAsync();
        var withEnd = await env.CreateEventAsync(closesAt: env.Now.AddHours(2));

        var none = await Assert.ThrowsAsync<EndReminderUnavailableException>(() => SetAsync(env, withoutEnd, true));
        env.Time.Advance(TimeSpan.FromHours(3));
        var past = await Assert.ThrowsAsync<EndReminderUnavailableException>(() => SetAsync(env, withEnd, true));

        Assert.Equal(409, none.StatusCode);
        Assert.Equal("END_REMINDER_UNAVAILABLE", past.Code);
        Assert.False(withoutEnd.EndReminderEnabled);
        Assert.False(withEnd.EndReminderEnabled);
    }

    [Fact]
    public async Task U3_enabling_a_closed_collection_is_unavailable_and_an_archived_one_is_EVENT_ARCHIVED()
    {
        var env = new TestEnvironment();
        var closed = await env.CreateEventAsync(closesAt: env.Now.AddDays(3));
        var archived = await env.CreateEventAsync(closesAt: env.Now.AddDays(3));
        closed.Close(archive: false, env.Now);
        archived.Close(archive: true, env.Now);

        await Assert.ThrowsAsync<EndReminderUnavailableException>(() => SetAsync(env, closed, true));
        await Assert.ThrowsAsync<EventArchivedException>(() => SetAsync(env, archived, true));
        await Assert.ThrowsAsync<EventArchivedException>(() => SetAsync(env, archived, false));
    }

    [Fact]
    public async Task U4_turning_it_off_is_idempotent_in_every_state_except_the_archive()
    {
        var env = new TestEnvironment();
        var active = await env.CreateEventAsync(closesAt: env.Now.AddDays(3));
        var noEnd = await env.CreateEventAsync();
        var closed = await env.CreateEventAsync(closesAt: env.Now.AddDays(3));
        closed.Close(archive: false, env.Now);
        await SetAsync(env, active, true);

        foreach (var photoEvent in new[] { active, active, noEnd, closed })
        {
            var dto = await SetAsync(env, photoEvent, false);
            Assert.Equal("off", dto.EndReminder.Status);
            Assert.False(photoEvent.EndReminderEnabled);
        }
    }

    [Fact]
    public async Task U4b_turning_it_off_after_it_was_sent_changes_nothing_and_the_status_stays_sent()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddHours(10));
        await SetAsync(env, photoEvent, true);
        await Job(env, new RecordingEndReminderSender()).HandleAsync(new SendEndReminders(), None);
        var sentAt = photoEvent.EndReminderSentAt;
        var updatedAt = photoEvent.UpdatedAt;
        env.Time.Advance(TimeSpan.FromMinutes(5));

        var dto = await SetAsync(env, photoEvent, false);

        Assert.Equal(new EndReminderDto(true, "sent", null, sentAt), dto.EndReminder);
        Assert.Equal(sentAt, photoEvent.EndReminderSentAt);
        Assert.Equal(updatedAt, photoEvent.UpdatedAt);
    }

    [Fact]
    public async Task U5_enabling_twice_changes_nothing_the_second_time()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddDays(3));
        await SetAsync(env, photoEvent, true);
        var updatedAt = photoEvent.UpdatedAt;
        env.Time.Advance(TimeSpan.FromMinutes(5));

        var dto = await SetAsync(env, photoEvent, true);

        Assert.Equal("scheduled", dto.EndReminder.Status);
        Assert.Equal(updatedAt, photoEvent.UpdatedAt);
    }

    [Fact]
    public async Task U5b_another_users_collection_is_404_and_stays_untouched()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddDays(3));

        var error = await Assert.ThrowsAsync<EventNotFoundException>(() => SetAsync(env, photoEvent, true, user: Guid.NewGuid()));

        Assert.Equal(404, error.StatusCode);
        Assert.False(photoEvent.EndReminderEnabled);
    }

    // ---- U6–U8: the reminder cancels itself

    [Fact]
    public async Task U6_closing_the_collection_cancels_the_reminder_and_reopening_does_not_bring_it_back()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddDays(3));
        await SetAsync(env, photoEvent, true);

        await new CloseEventHandler(env.EventServices).HandleAsync(new CloseEvent(TestEnvironment.Owner, photoEvent.Id, false), None);
        Assert.False(photoEvent.EndReminderEnabled);

        photoEvent.Reopen(env.Now.AddDays(5), env.Now);
        Assert.False(photoEvent.EndReminderEnabled);
        Assert.False(photoEvent.IsEndReminderDue(env.Now.AddDays(4.5)));
    }

    [Fact]
    public async Task U7_removing_the_end_date_cancels_the_reminder_and_moving_it_keeps_it()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddDays(3));
        await SetAsync(env, photoEvent, true);
        var update = new UpdateEventHandler(env.EventServices);

        var moved = await update.HandleAsync(new UpdateEvent(TestEnvironment.Owner, photoEvent.Id,
            new UpdatePhotoEventRequest("Wesele", null, null, null, new EventRulesRequest(env.Now.AddDays(10), "optional", null, false, null, true))), None);
        Assert.Equal(new EndReminderDto(true, "scheduled", env.Now.AddDays(9), null), moved.EndReminder);

        var cleared = await update.HandleAsync(new UpdateEvent(TestEnvironment.Owner, photoEvent.Id,
            new UpdatePhotoEventRequest("Wesele", null, null, null, new EventRulesRequest(null, "optional", null, false, null, true))), None);
        Assert.Equal("off", cleared.EndReminder.Status);
        Assert.False(photoEvent.EndReminderEnabled);
    }

    [Fact]
    public async Task U8_the_job_does_not_send_after_the_collection_was_closed()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddDays(3));
        await SetAsync(env, photoEvent, true);
        photoEvent.Close(archive: false, env.Now);
        env.Time.Advance(TimeSpan.FromDays(2.5));
        var sender = new RecordingEndReminderSender();

        await Job(env, sender).HandleAsync(new SendEndReminders(), None);

        Assert.Equal(0, sender.Attempts);
        Assert.Null(photoEvent.EndReminderSentAt);
    }

    // ---- U9–U10: when it is due

    [Fact]
    public async Task U9_it_is_due_from_exactly_24h_before_until_the_end()
    {
        var env = new TestEnvironment();
        var closesAt = env.Now.AddDays(3);
        var photoEvent = await env.CreateEventAsync(closesAt: closesAt);
        await SetAsync(env, photoEvent, true);

        Assert.False(photoEvent.IsEndReminderDue(closesAt - Lead - TimeSpan.FromTicks(1)));
        Assert.True(photoEvent.IsEndReminderDue(closesAt - Lead));
        Assert.True(photoEvent.IsEndReminderDue(closesAt.AddTicks(-1)));
        Assert.False(photoEvent.IsEndReminderDue(closesAt));
    }

    [Fact]
    public async Task U10_it_is_not_due_when_off_sent_or_the_owner_is_suspended_and_late_enabling_is_due_at_once()
    {
        var env = new TestEnvironment();
        var closesAt = env.Now.AddHours(5);
        var photoEvent = await env.CreateEventAsync(closesAt: closesAt);
        Assert.False(photoEvent.IsEndReminderDue(env.Now));

        await SetAsync(env, photoEvent, true);
        Assert.True(photoEvent.IsEndReminderDue(env.Now));

        photoEvent.SetOwnerSuspended(true, env.Now);
        Assert.False(photoEvent.IsEndReminderDue(env.Now));
        photoEvent.SetOwnerSuspended(false, env.Now);
        Assert.True(photoEvent.IsEndReminderDue(env.Now));

        photoEvent.EndReminderSent(env.Now);
        Assert.False(photoEvent.IsEndReminderDue(env.Now));
    }

    // ---- U11–U13: the job

    [Fact]
    public async Task U11_the_job_sends_one_reminder_and_never_a_second_one()
    {
        var env = new TestEnvironment();
        var closesAt = env.Now.AddDays(3);
        var photoEvent = await env.CreateEventAsync(closesAt: closesAt);
        await SetAsync(env, photoEvent, true);
        var sender = new RecordingEndReminderSender();
        var job = Job(env, sender);

        await job.HandleAsync(new SendEndReminders(), None);
        Assert.Empty(sender.Queued);

        env.Time.Advance(TimeSpan.FromDays(2) + TimeSpan.FromMinutes(1));
        var saves = env.Events.Saves;
        await job.HandleAsync(new SendEndReminders(), None);
        await job.HandleAsync(new SendEndReminders(), None);

        var mail = Assert.Single(sender.Queued);
        Assert.Equal(photoEvent.Id, mail.EventId);
        Assert.Equal(TestEnvironment.Owner, mail.OwnerUserId);
        Assert.Equal("Wesele Ani i Tomka", mail.CollectionName);
        Assert.Equal(closesAt, mail.ClosesAtUtc);
        Assert.Equal($"https://api.example/app/photo-drop/{photoEvent.Id}", mail.PanelUrl);
        Assert.Equal(env.Now, photoEvent.EndReminderSentAt);
        Assert.Equal(saves + 1, env.Events.Saves);
    }

    [Fact]
    public async Task U12_after_sending_neither_moving_the_date_nor_closing_and_reopening_sends_it_again()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddHours(10));
        await SetAsync(env, photoEvent, true);
        var sender = new RecordingEndReminderSender();
        await Job(env, sender).HandleAsync(new SendEndReminders(), None);
        var sentAt = photoEvent.EndReminderSentAt;
        Assert.Single(sender.Queued);

        await new UpdateEventHandler(env.EventServices).HandleAsync(new UpdateEvent(TestEnvironment.Owner, photoEvent.Id,
            new UpdatePhotoEventRequest("Wesele", null, null, null, new EventRulesRequest(env.Now.AddDays(9), "optional", null, false, null, true))), None);
        photoEvent.Close(archive: false, env.Now);
        photoEvent.Reopen(env.Now.AddDays(2), env.Now);
        env.Time.Advance(TimeSpan.FromDays(1.5));
        await Job(env, sender).HandleAsync(new SendEndReminders(), None);

        Assert.Single(sender.Queued);
        Assert.Equal(sentAt, photoEvent.EndReminderSentAt);
        var dto = await env.EventServices.ToDtoAsync(photoEvent, None);
        Assert.Equal(new EndReminderDto(false, "sent", null, sentAt), dto.EndReminder);
        await Assert.ThrowsAsync<EndReminderUnavailableException>(() => SetAsync(env, photoEvent, true));
    }

    [Fact]
    public async Task U13_a_failing_lookup_leaves_the_reminder_open_for_the_next_run_and_does_not_block_other_collections()
    {
        var env = new TestEnvironment();
        var first = await env.CreateEventAsync(closesAt: env.Now.AddHours(3));
        var second = await env.CreateEventAsync(closesAt: env.Now.AddHours(4));
        await SetAsync(env, first, true);
        await SetAsync(env, second, true);
        var down = true;
        var sender = new RecordingEndReminderSender
        {
            Script = mail => mail.EventId == first.Id && down ? throw new HttpRequestException("identity down") : true,
        };

        await Job(env, sender).HandleAsync(new SendEndReminders(), None);

        Assert.Null(first.EndReminderSentAt);
        Assert.True(first.EndReminderEnabled);
        Assert.NotNull(second.EndReminderSentAt);

        down = false;
        await Job(env, sender).HandleAsync(new SendEndReminders(), None);

        Assert.NotNull(first.EndReminderSentAt);
        Assert.Equal([second.Id, first.Id], sender.Queued.Select(m => m.EventId));
    }

    [Fact]
    public async Task U14b_without_a_verified_owner_the_reminder_is_switched_off_and_not_retried()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddHours(3));
        await SetAsync(env, photoEvent, true);
        var sender = new RecordingEndReminderSender { Script = _ => false };

        await Job(env, sender).HandleAsync(new SendEndReminders(), None);
        await Job(env, sender).HandleAsync(new SendEndReminders(), None);

        Assert.Equal(1, sender.Attempts);
        Assert.False(photoEvent.EndReminderEnabled);
        Assert.Null(photoEvent.EndReminderSentAt);
        Assert.Empty(sender.Queued);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/relative")]
    [InlineData("http://fr-tech.pl")]
    [InlineData("https://user:secret@fr-tech.pl")]
    [InlineData("ftp://fr-tech.pl")]
    public async Task U16_without_an_absolute_https_public_address_nothing_is_queued_and_the_reminder_waits(string publicBaseUrl)
    {
        var env = new TestEnvironment();
        env.Configuration.PublicBaseUrl = publicBaseUrl;
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddHours(10));
        await SetAsync(env, photoEvent, true);
        var sender = new RecordingEndReminderSender();

        await Job(env, sender).HandleAsync(new SendEndReminders(), None);

        Assert.Equal(0, sender.Attempts);
        Assert.Null(photoEvent.EndReminderSentAt);
        Assert.True(photoEvent.EndReminderEnabled);

        env.Configuration.PublicBaseUrl = "https://fr-tech.pl/";
        await Job(env, sender).HandleAsync(new SendEndReminders(), None);

        Assert.Equal($"https://fr-tech.pl/app/photo-drop/{photoEvent.Id}", Assert.Single(sender.Queued).PanelUrl);
        Assert.NotNull(photoEvent.EndReminderSentAt);
    }

    [Fact]
    public async Task U16b_plain_http_is_allowed_only_on_a_loopback_host_for_the_local_stack()
    {
        var env = new TestEnvironment();
        env.Configuration.PublicBaseUrl = "http://localhost:8080";
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddHours(10));
        await SetAsync(env, photoEvent, true);
        var sender = new RecordingEndReminderSender();

        await Job(env, sender).HandleAsync(new SendEndReminders(), None);

        Assert.Equal($"http://localhost:8080/app/photo-drop/{photoEvent.Id}", Assert.Single(sender.Queued).PanelUrl);
    }

    // ---- U15: what the API says

    [Fact]
    public async Task U15_the_dto_has_the_three_statuses_and_carries_no_address()
    {
        var env = new TestEnvironment();
        var closesAt = env.Now.AddDays(3);
        var photoEvent = await env.CreateEventAsync(closesAt: closesAt);
        var json = new List<string>();

        json.Add(JsonSerializer.Serialize((await env.EventServices.ToDtoAsync(photoEvent, None)).EndReminder, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        json.Add(JsonSerializer.Serialize((await SetAsync(env, photoEvent, true)).EndReminder, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        env.Time.Advance(TimeSpan.FromDays(2.5));
        await Job(env, new RecordingEndReminderSender()).HandleAsync(new SendEndReminders(), None);
        json.Add(JsonSerializer.Serialize((await env.EventServices.ToDtoAsync(photoEvent, None)).EndReminder, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        Assert.Contains("\"status\":\"off\"", json[0]);
        Assert.Contains("\"status\":\"scheduled\"", json[1]);
        Assert.Contains("\"status\":\"sent\"", json[2]);
        Assert.Contains("\"scheduledFor\":\"2026-12-08T12:00:00", json[1]);
        Assert.DoesNotContain("@", string.Concat(json));
    }

    [Fact]
    public void U15b_the_request_needs_the_enabled_property()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        Assert.True(JsonSerializer.Deserialize<EndReminderRequest>("""{"enabled":true}""", web)!.Enabled);
        Assert.False(JsonSerializer.Deserialize<EndReminderRequest>("""{"enabled":false}""", web)!.Enabled);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<EndReminderRequest>("{}", web));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<EndReminderRequest>("""{"enabled":"yes"}""", web));
    }

    // ---- the sender: Identity lookup + Mailer message through the bus

    [Fact]
    public async Task Sender_publishes_the_owner_id_and_the_reminder_but_never_an_address()
    {
        await using var provider = new ServiceCollection().AddMassTransitTestHarness().BuildServiceProvider(true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        var eventId = Guid.NewGuid();
        var closesAt = new DateTime(2026, 12, 15, 17, 0, 0, DateTimeKind.Unspecified);
        var identity = new FakeIdentity(new UserReply { Id = "x", Email = "anna@example.com", Name = "Anna", Language = "en", EmailConfirmed = true });

        await using (var scope = provider.CreateAsyncScope())
        {
            var sender = new EndReminderSender(identity, CallOptions(), scope.ServiceProvider.GetRequiredService<IPublishEndpoint>());
            var queued = await sender.QueueAsync(new EndReminderMail(eventId, TestEnvironment.Owner, "Wesele", closesAt, "https://x/app/photo-drop/1"), None);
            Assert.True(queued);
        }

        var message = Assert.Single(harness.Published.Select<CollectionEndReminderEmail>()).Context.Message;
        Assert.Equal(eventId, message.Id);
        Assert.Equal(TestEnvironment.Owner, message.OwnerUserId);
        Assert.Equal("Wesele", message.CollectionName);
        Assert.Equal(DateTimeKind.Utc, message.ClosesAtUtc.Kind);
        Assert.Equal(closesAt, message.ClosesAtUtc);
        Assert.Equal("https://x/app/photo-drop/1", message.PanelUrl);
        Assert.Equal(TestEnvironment.Owner.ToString(), identity.AskedFor);
        var json = JsonSerializer.Serialize(message);
        Assert.DoesNotContain("anna@example.com", json);
        Assert.DoesNotContain("Anna", json);
    }

    [Theory]
    [InlineData(false, StatusCode.OK)]
    [InlineData(true, StatusCode.NotFound)]
    public async Task Sender_queues_nothing_for_an_unverified_or_missing_owner(bool missing, StatusCode _)
    {
        await using var provider = new ServiceCollection().AddMassTransitTestHarness().BuildServiceProvider(true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        var identity = missing
            ? new FakeIdentity(new RpcException(new Status(StatusCode.NotFound, "no user")))
            : new FakeIdentity(new UserReply { Id = "x", Email = "anna@example.com", Name = "Anna", EmailConfirmed = false });

        await using var scope = provider.CreateAsyncScope();
        var sender = new EndReminderSender(identity, CallOptions(), scope.ServiceProvider.GetRequiredService<IPublishEndpoint>());
        var queued = await sender.QueueAsync(new EndReminderMail(Guid.NewGuid(), TestEnvironment.Owner, "Wesele", DateTime.UtcNow, "https://x"), None);

        Assert.False(queued);
        Assert.False(await harness.Published.Any<CollectionEndReminderEmail>());
    }

    [Fact]
    public async Task Sender_lets_an_unreachable_identity_surface_as_a_temporary_error()
    {
        await using var provider = new ServiceCollection().AddMassTransitTestHarness().BuildServiceProvider(true);
        await using var scope = provider.CreateAsyncScope();
        var identity = new FakeIdentity(new RpcException(new Status(StatusCode.Unavailable, "down")));
        var sender = new EndReminderSender(identity, CallOptions(), scope.ServiceProvider.GetRequiredService<IPublishEndpoint>());

        await Assert.ThrowsAnyAsync<CustomException>(() =>
            sender.QueueAsync(new EndReminderMail(Guid.NewGuid(), TestEnvironment.Owner, "Wesele", DateTime.UtcNow, "https://x"), None));
    }

    private static InternalCallOptions CallOptions() => new(new FixedToken(), TimeProvider.System);

    private sealed class FixedToken : IInternalTokenFactory
    {
        public string CreateToken() => "test-token";
    }

    private sealed class FakeIdentity : IdentityRpc.IdentityRpcClient
    {
        private readonly UserReply? _reply;
        private readonly RpcException? _error;

        public FakeIdentity(UserReply reply) => _reply = reply;

        public FakeIdentity(RpcException error) => _error = error;

        public string? AskedFor { get; private set; }

        public override AsyncUnaryCall<UserReply> GetUserAsync(UserRequest request, Metadata? headers = null, DateTime? deadline = null,
            CancellationToken cancellationToken = default)
        {
            AskedFor = request.Id;
            var task = _error is not null ? Task.FromException<UserReply>(_error) : Task.FromResult(_reply!);
            return new AsyncUnaryCall<UserReply>(task, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });
        }
    }
}
