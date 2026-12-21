using Mailer.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Notification.Application.Abstractions;
using Notification.Application.Commands;
using Notification.Application.Services;
using Notification.Application.Validators;
using Notification.Contracts;
using Notification.Core.Configuration;

namespace FrTech.Notification.Tests.Unit;

/// <summary>PhotoDrop texts arrive as a key and parameters and are written here in the language of the recipient's account (MOD-09).</summary>
public class MessageKeyTests
{
    private readonly AdminSendsTests.FakeRepository _repository = new();
    private readonly Publisher _publisher = new();
    private readonly Directory _directory = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));

    private SendDirectNotificationHandler Handler => new(_repository, _publisher, _directory,
        new NotificationEmailService(_repository, _publisher, _directory,
            Options.Create(new NotificationConfiguration { FrontendBaseUrl = "https://fr-tech.pl" }), _time,
            NullLogger<NotificationEmailService>.Instance),
        _time, NullLogger<SendDirectNotificationHandler>.Instance);

    private static Dictionary<string, string> Name(string name, int? count = null)
    {
        var parameters = new Dictionary<string, string> { ["name"] = name };
        if (count is { } number)
        {
            parameters["count"] = number.ToString();
        }

        return parameters;
    }

    private async Task<(string Title, string Text)> SendAsync(string language, string? key, Dictionary<string, string>? parameters,
        string fallbackTitle = "Zapas tytuł", string fallbackText = "Zapas treść")
    {
        var recipient = _directory.Add(language);
        var dto = await Handler.HandleAsync(new SendDirectNotification(recipient, fallbackTitle, fallbackText, null, false, null, null, key,
            parameters), default);
        return (dto!.Title, dto.Text);
    }

    [Theory]
    [InlineData("pl", "photodrop.auto-closed", "Zbiórka zamknięta automatycznie", "»Wesele« osiągnęła termin zamknięcia. Zdjęcia zostają w Twojej chmurze.")]
    [InlineData("en", "photodrop.auto-closed", "Photo collection closed automatically", "»Wesele« reached its closing time. The photos stay in your cloud.")]
    [InlineData("pl", "photodrop.storage-lost", "Brak dostępu do chmury", "Goście nie mogą wysyłać zdjęć do »Wesele«. Połącz chmurę ponownie.")]
    [InlineData("en", "photodrop.storage-lost", "No access to the cloud", "Guests cannot send photos to »Wesele«. Connect the cloud again.")]
    [InlineData("pl", "photodrop.low-space", "Mało miejsca w chmurze", "W chmurze zbiórki »Wesele« zostało mniej niż 1 GB.")]
    [InlineData("en", "photodrop.low-space", "Low space in the cloud", "The cloud of »Wesele« has less than 1 GB free.")]
    public async Task Each_text_is_written_in_the_language_of_the_account(string language, string key, string title, string text) =>
        Assert.Equal((title, text), await SendAsync(language, key, Name("Wesele")));

    [Theory]
    [InlineData("pl", 1, "1 nowe zdjęcie w »Wesele«")]
    [InlineData("pl", 2, "2 nowe zdjęcia w »Wesele«")]
    [InlineData("pl", 4, "4 nowe zdjęcia w »Wesele«")]
    [InlineData("pl", 5, "5 nowych zdjęć w »Wesele«")]
    [InlineData("pl", 12, "12 nowych zdjęć w »Wesele«")]
    [InlineData("pl", 22, "22 nowe zdjęcia w »Wesele«")]
    [InlineData("pl", 112, "112 nowych zdjęć w »Wesele«")]
    [InlineData("en", 1, "1 new photo in »Wesele«")]
    [InlineData("en", 2, "2 new photos in »Wesele«")]
    public async Task New_photos_use_the_plural_form_of_the_language(string language, int count, string text)
    {
        var (title, actual) = await SendAsync(language, "photodrop.new-photos", Name("Wesele", count));

        Assert.Equal(language == "pl" ? "Nowe zdjęcia" : "New photos", title);
        Assert.Equal(text, actual);
    }

    [Fact]
    public async Task A_message_without_a_key_keeps_the_text_of_the_sender()
    {
        Assert.Equal(("Zapas tytuł", "Zapas treść"), await SendAsync("en", null, null));
        Assert.Equal(("Zapas tytuł", "Zapas treść"), await SendAsync("en", null, Name("Wesele")));
    }

    [Theory]
    [InlineData("photodrop.does-not-exist")]
    [InlineData("Field_Title")]
    [InlineData("")]
    public async Task An_unknown_key_gives_the_fallback_text_not_an_error(string key) =>
        Assert.Equal(("Zapas tytuł", "Zapas treść"), await SendAsync("pl", key, Name("Wesele")));

    [Fact]
    public async Task A_collection_name_with_markup_stays_plain_text_and_cannot_inject_placeholders()
    {
        var (_, text) = await SendAsync("en", "photodrop.low-space", Name("<b>Wesele</b> {count}"));

        Assert.Equal("The cloud of »<b>Wesele</b> {count}« has less than 1 GB free.", text);
    }

    [Fact]
    public async Task The_e_mail_carries_the_text_in_the_same_language()
    {
        var recipient = _directory.Add("en");

        await Handler.HandleAsync(new SendDirectNotification(recipient, "Zapas", "Zapas", null, true, null, null, "photodrop.new-photos",
            Name("Wesele", 3)), default);

        var mail = Assert.Single(_publisher.Published.OfType<NotificationEmail>());
        Assert.Equal(("New photos", "3 new photos in »Wesele«", "en"), (mail.NotificationTitle, mail.NotificationText, mail.Language));
    }

    [Fact]
    public void The_validator_still_needs_the_fallback_text_and_bounds_the_key_and_parameters()
    {
        var validator = new SendUserNotificationValidator();
        SendUserNotification Message(string? key = "photodrop.new-photos", Dictionary<string, string>? parameters = null, string text = "x") =>
            new(Guid.NewGuid(), Guid.NewGuid(), "T", text, null, false, key, parameters ?? Name("a"));

        Assert.True(validator.Validate(Message()).IsValid);
        Assert.False(validator.Validate(Message(text: "")).IsValid);
        Assert.False(validator.Validate(Message(key: new string('k', 65))).IsValid);
        Assert.False(validator.Validate(Message(parameters: Enumerable.Range(0, 9).ToDictionary(i => $"p{i}", _ => "v"))).IsValid);
        Assert.False(validator.Validate(Message(parameters: Name(new string('x', 201)))).IsValid);
    }

    private sealed class Directory : IUserDirectory
    {
        private readonly Dictionary<Guid, DirectoryUser> _users = [];

        public Guid Add(string language)
        {
            var user = new DirectoryUser(Guid.NewGuid(), $"{language}@example.com", true, language);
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
