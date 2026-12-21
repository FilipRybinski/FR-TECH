using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Notification.Contracts;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Storage;
using PhotoDrop.Infrastructure.Messaging;

namespace FrTech.PhotoDrop.Tests.Unit;

/// <summary>The owner's notifications go out as a key and parameters; the Polish text is only the fallback (MOD-09).</summary>
public class OwnerMessageTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task Auto_close_sends_the_key_and_the_name()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(closesAt: env.Now.AddHours(1));
        env.Time.Advance(TimeSpan.FromHours(1));

        await new AutoCloseEventsHandler(env.Events, env.Notifier, env.Cache, env.Time).HandleAsync(new AutoCloseEvents(), None);

        var sent = Assert.Single(env.Notifier.Sent);
        Assert.Equal("photodrop.auto-closed", sent.Key);
        Assert.Equal(photoEvent.Name, sent.Parameters["name"]);
        Assert.Equal("Zbiórka zamknięta automatycznie", sent.Title);
    }

    [Fact]
    public async Task New_photos_send_the_key_the_count_and_the_name()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        photoEvent.UploadFinished();
        photoEvent.UploadFinished();

        await new NotifyOwnersHandler(env.Events, env.Notifier, env.Time).HandleAsync(new NotifyOwners(), None);

        var sent = Assert.Single(env.Notifier.Sent);
        Assert.Equal("photodrop.new-photos", sent.Key);
        Assert.Equal(new Dictionary<string, string> { ["name"] = photoEvent.Name, ["count"] = "2" }, sent.Parameters);
        Assert.Contains("2", sent.Text);
    }

    [Fact]
    public async Task Lost_cloud_and_low_space_send_their_keys()
    {
        var env = new TestEnvironment();
        var lost = await env.CreateEventAsync();
        lost.Storage!.Failed("TOKEN_INVALID");
        var low = await env.CreateEventAsync(env.Connection(subject: "subject-2"));
        low.Storage!.Tested(new ConnectionTestResult(true, env.Now,
            [new ConnectionTestStep(TestSteps.Quota, TestStepStatus.Warn, "LOW_SPACE", 100, 1)]));
        Assert.True(low.Storage.LowSpace);

        await new NotifyOwnersHandler(env.Events, env.Notifier, env.Time).HandleAsync(new NotifyOwners(), None);

        Assert.Equal(["photodrop.low-space", "photodrop.storage-lost"], env.Notifier.Sent.Select(s => s.Key).Order());
    }

    [Fact]
    public async Task The_message_to_Notification_carries_the_key_the_parameters_and_the_fallback_text()
    {
        await using var provider = new ServiceCollection().AddMassTransitTestHarness().BuildServiceProvider(true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        var owner = Guid.NewGuid();
        await using (var scope = provider.CreateAsyncScope())
        {
            await new OwnerNotifier(scope.ServiceProvider.GetRequiredService<IPublishEndpoint>())
                .NotifyAsync(owner, OwnerTexts.NewPhotos(5, "<b>Wesele</b>"), "/app/photo-drop/x", None);
        }

        var message = Assert.Single(harness.Published.Select<SendUserNotification>()).Context.Message;
        Assert.Equal(owner, message.RecipientId);
        Assert.Equal("photodrop.new-photos", message.MessageKey);
        Assert.Equal(new Dictionary<string, string> { ["name"] = "<b>Wesele</b>", ["count"] = "5" }, message.MessageParameters);
        Assert.Equal("Nowe zdjęcia", message.Title);
        Assert.Contains("<b>Wesele</b>", message.Text);
    }
}
