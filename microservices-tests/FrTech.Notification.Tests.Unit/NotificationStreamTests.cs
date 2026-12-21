using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Notification.Infrastructure.Realtime;
using Shared.Infrastructure.Serialization;

namespace FrTech.Notification.Tests.Unit;

public sealed class NotificationStreamTests
{
    [Fact]
    public void Personal_events_only_reach_the_matching_user_and_language()
    {
        var options = new JsonOptions();
        options.SerializerOptions.Converters.Add(new UtcDateTimeConverter());
        var streams = new NotificationStreams(Options.Create(options));
        var user = Guid.NewGuid();
        using var recipient = streams.Subscribe("pl", user);
        using var guest = streams.Subscribe("pl", null);
        using var otherUser = streams.Subscribe("pl", Guid.NewGuid());
        using var otherLanguage = streams.Subscribe("en", user);

        var createdAt = new DateTime(2026, 12, 9);
        streams.Publish("pl", user, "notificationCreated", new { Title = "Wiadomość", CreatedAt = createdAt });

        Assert.True(recipient.Reader.TryRead(out var frame));
        Assert.StartsWith("event: notificationCreated\ndata: {", frame);
        Assert.Contains("\"title\":", frame);
        Assert.Contains("\"createdAt\":\"2026-12-09T00:00:00Z\"", frame);
        Assert.False(guest.Reader.TryRead(out _));
        Assert.False(otherUser.Reader.TryRead(out _));
        Assert.False(otherLanguage.Reader.TryRead(out _));
    }

    [Fact]
    public void Public_events_reach_guests_and_users_in_the_requested_language()
    {
        var streams = new NotificationStreams(Options.Create(new JsonOptions()));
        using var guest = streams.Subscribe("pl", null);
        using var signedIn = streams.Subscribe("pl", Guid.NewGuid());
        using var otherLanguage = streams.Subscribe("en", null);

        streams.Publish("pl", null, "notificationWithdrawn", new { Id = Guid.NewGuid() });

        Assert.True(guest.Reader.TryRead(out var frame));
        Assert.True(signedIn.Reader.TryRead(out var userFrame));
        Assert.Equal(frame, userFrame);
        Assert.False(otherLanguage.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Overflow_closes_a_slow_stream_without_delaying_other_listeners()
    {
        var streams = new NotificationStreams(Options.Create(new JsonOptions()));
        using var slow = streams.Subscribe("pl", null);
        using var fast = streams.Subscribe("pl", null);
        for (var index = 0; index < 40; index++)
        {
            streams.Publish("pl", null, "notificationCreated", index);
            Assert.True(fast.Reader.TryRead(out _));
        }

        var buffered = 0;
        while (slow.Reader.TryRead(out _)) buffered++;

        Assert.InRange(buffered, 1, 39);
        await slow.Reader.Completion.WaitAsync(TimeSpan.FromSeconds(1));
    }
}
