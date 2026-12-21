using Mailer.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Notification.Application.Abstractions;
using Notification.Application.Commands;
using Notification.Application.Services;
using Notification.Core.Configuration;

namespace FrTech.Notification.Tests.Unit;

/// <summary>A message an administrator writes to one person is mailed at once; automatic mail keeps the 15-minute interval (MOD-10).</summary>
public class AdminEmailIntervalTests
{
    private readonly AdminSendsTests.FakeRepository _repository = new();
    private readonly Publisher _publisher = new();
    private readonly Directory _directory = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
    private readonly Guid _admin = Guid.NewGuid();

    private SendDirectNotificationHandler Handler => new(_repository, _publisher, _directory,
        new NotificationEmailService(_repository, _publisher, _directory,
            Options.Create(new NotificationConfiguration { FrontendBaseUrl = "https://fr-tech.pl" }), _time,
            NullLogger<NotificationEmailService>.Instance),
        _time, NullLogger<SendDirectNotificationHandler>.Instance);

    private int Emails => _publisher.Published.OfType<NotificationEmail>().Count();

    private Task SendAsync(Guid recipient, Guid? sender, Guid? id = null) =>
        Handler.HandleAsync(new SendDirectNotification(recipient, "Tytuł", "Treść", null, true, sender, id), default);

    [Fact]
    public async Task Two_admin_messages_to_one_person_within_a_minute_give_two_emails()
    {
        var person = _directory.Add(true);

        await SendAsync(person, _admin);
        _time.Advance(TimeSpan.FromSeconds(30));
        await SendAsync(person, _admin);

        Assert.Equal(2, Emails);
    }

    [Fact]
    public async Task A_person_with_notification_emails_off_gets_no_email_from_an_admin()
    {
        var person = _directory.Add(false);

        await SendAsync(person, _admin);

        Assert.Equal(0, Emails);
        Assert.Single(_repository.Items);
    }

    [Fact]
    public async Task A_redelivered_admin_message_with_the_same_id_gives_no_second_email()
    {
        var person = _directory.Add(true);
        var id = Guid.NewGuid();

        await SendAsync(person, _admin, id);
        await SendAsync(person, _admin, id);

        Assert.Equal(1, Emails);
        Assert.Single(_repository.Items);
    }

    [Fact]
    public async Task Automatic_notifications_keep_the_interval()
    {
        var person = _directory.Add(true);

        await SendAsync(person, null);
        _time.Advance(TimeSpan.FromSeconds(30));
        await SendAsync(person, null);

        Assert.Equal(1, Emails);
        Assert.Equal(2, _repository.Items.Count);
    }

    private sealed class Directory : IUserDirectory
    {
        private readonly Dictionary<Guid, DirectoryUser> _users = [];

        public Guid Add(bool emails)
        {
            var user = new DirectoryUser(Guid.NewGuid(), "person@example.com", emails);
            _users[user.Id] = user;
            return user.Id;
        }

        public Task<DirectoryUser?> FindAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(_users.GetValueOrDefault(id));

        public Task<IReadOnlyList<DirectoryUser>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DirectoryUser>>(ids.Where(_users.ContainsKey).Select(id => _users[id]).ToList());

        public Task<string?> CreateUnsubscribeUrlAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<string?>("https://fr-tech.pl/unsubscribe?token=t");
    }

    private sealed class Publisher : IIntegrationEventPublisher
    {
        public List<object> Published { get; } = [];

        public Task PublishAsync<T>(T message, CancellationToken cancellationToken) where T : class
        {
            Published.Add(message);
            return Task.CompletedTask;
        }
    }
}
