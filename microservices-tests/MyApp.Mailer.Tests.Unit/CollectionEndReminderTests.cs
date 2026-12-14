using Mailer.Contracts;
using Mailer.Core.Configuration;
using Mailer.Infrastructure.Mailbox;
using Mailer.Infrastructure.Mailbox.Handlers;
using Mailer.Infrastructure.Mailbox.Recipients;
using Mailer.Infrastructure.Mailbox.Rendering;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MyApp.Mailer.Tests.Unit;

public class CollectionEndReminderTests
{
    private const string PanelUrl = "https://fr-tech.pl/app/photo-drop/0193a1b2-0000-7000-8000-000000000001";
    private static readonly Guid Owner = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private readonly CapturingSender _sender = new();
    private readonly FakeRecipients _recipients = new(new Recipient("anna@example.com", "Anna", "pl", true));

    private CollectionEndReminderEmailMailboxHandler Handler => new(
        new HandlebarsEmailTemplateRenderer(Options.Create(new EmailBrandingConfiguration { AppUrl = "https://fr-tech.pl" }),
            new FakeTimeProvider(Now)),
        new EmailComposer(Options.Create(new MailboxConfiguration { SenderName = "FR-TECH", SenderAddress = "no-reply@fr-tech.pl" })),
        _sender,
        _recipients,
        new FakeTimeProvider(Now),
        NullLogger<CollectionEndReminderEmailMailboxHandler>.Instance);

    private static CollectionEndReminderEmail Reminder(DateTime closesAtUtc, string name = "Wesele Ani i Tomka", Guid? id = null) =>
        new(id ?? Guid.NewGuid(), Owner, name, closesAtUtc, PanelUrl);

    [Fact]
    public async Task Polish_reminder_has_the_name_the_zoned_deadline_and_the_panel_link()
    {
        // 17:00 UTC in December = 18:00 CET.
        await Handler.HandleAsync(Reminder(new DateTime(2026, 12, 15, 17, 0, 0, DateTimeKind.Utc)), default);

        var message = _sender.Sent.Single();
        Assert.Equal("anna@example.com", message.To.Mailboxes.Single().Address);
        Assert.Equal("Zbiórka »Wesele Ani i Tomka« kończy się za 24 h – FR-TECH", message.Subject);
        Assert.Contains("kończy się 15 grudnia 2026, 18:00 (czas polski, CET)", message.TextBody);
        Assert.Contains("kończy się 15 grudnia 2026, 18:00 (czas polski, CET)", message.HtmlBody);
        Assert.Contains($"Otwórz panel zbiórki: {PanelUrl}", message.TextBody);
        Assert.Contains($"href=\"{PanelUrl}\"", message.HtmlBody);
        Assert.Contains("Panel wymaga zalogowania", message.TextBody);
        Assert.Contains("Wysyłamy je tylko raz dla każdej zbiórki.", message.TextBody);
        Assert.DoesNotContain("Wyłączysz", message.TextBody);
        Assert.DoesNotContain("{{", message.HtmlBody);
        Assert.DoesNotContain("{{", message.TextBody);
        Assert.DoesNotContain("token", message.HtmlBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task English_reminder_names_the_summer_zone_for_a_summer_deadline()
    {
        // 16:00 UTC in July = 18:00 CEST.
        _recipients.Current = new Recipient("anna@example.com", "Anna", "en", true);

        await Handler.HandleAsync(Reminder(new DateTime(2027, 7, 15, 16, 0, 0, DateTimeKind.Utc), "Wedding"), default);

        var message = _sender.Sent.Single();
        Assert.Equal("Your collection “Wedding” ends in 24 hours – FR-TECH", message.Subject);
        Assert.Contains("ends on 15 July 2027, 18:00 (Polish time, CEST)", message.TextBody);
        Assert.Contains("Open collection panel", message.HtmlBody);
        Assert.Contains("We send it only once per collection.", message.TextBody);
        Assert.DoesNotContain("turn it off", message.TextBody);
    }

    [Theory]
    [InlineData("pl", "Zbiórka »Wesele« kończy się wkrótce – FR-TECH")]
    [InlineData("en", "Your collection “Wesele” ends soon – FR-TECH")]
    public async Task A_reminder_switched_on_late_does_not_promise_24_hours_in_the_subject(string language, string subject)
    {
        _recipients.Current = new Recipient("anna@example.com", "Anna", language, true);

        await Handler.HandleAsync(Reminder(Now.UtcDateTime.AddHours(5), "Wesele"), default);

        Assert.Equal(subject, _sender.Sent.Single().Subject);
    }

    [Fact]
    public async Task The_subject_promises_24_hours_only_while_at_least_23_hours_are_left()
    {
        await Handler.HandleAsync(Reminder(Now.UtcDateTime.AddHours(23), "A"), default);
        await Handler.HandleAsync(Reminder(Now.UtcDateTime.AddHours(23).AddMinutes(-1), "B"), default);

        Assert.Equal(["Zbiórka »A« kończy się za 24 h – FR-TECH", "Zbiórka »B« kończy się wkrótce – FR-TECH"],
            _sender.Sent.Select(m => m.Subject));
    }

    [Fact]
    public async Task The_address_and_language_are_read_when_sending_not_when_the_message_was_queued()
    {
        _recipients.Current = new Recipient("new-address@example.com", "Anna", "en", true);

        await Handler.HandleAsync(Reminder(Now.UtcDateTime.AddHours(24)), default);

        var message = _sender.Sent.Single();
        Assert.Equal("new-address@example.com", message.To.Mailboxes.Single().Address);
        Assert.StartsWith("Your collection", message.Subject);
        Assert.Equal(Owner, _recipients.AskedFor.Single());
    }

    [Theory]
    [InlineData("anna@example.com", false)]
    [InlineData("", true)]
    [InlineData("  ", true)]
    public async Task Nothing_is_sent_to_an_address_that_is_not_verified_or_empty(string email, bool confirmed)
    {
        _recipients.Current = new Recipient(email, "Anna", "pl", confirmed);

        await Handler.HandleAsync(Reminder(Now.UtcDateTime.AddHours(24)), default);

        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task Nothing_is_sent_when_the_owner_is_gone()
    {
        _recipients.Current = null;

        await Handler.HandleAsync(Reminder(Now.UtcDateTime.AddHours(24)), default);

        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task Nothing_is_sent_after_the_collection_has_ended_and_identity_is_not_asked()
    {
        await Handler.HandleAsync(Reminder(Now.UtcDateTime.AddMinutes(-1)), default);

        Assert.Empty(_sender.Sent);
        Assert.Empty(_recipients.AskedFor);
    }

    [Fact]
    public async Task A_failing_identity_surfaces_so_the_message_is_retried_and_nothing_is_sent()
    {
        _recipients.Failure = new HttpRequestException("identity down");

        await Assert.ThrowsAsync<HttpRequestException>(() => Handler.HandleAsync(Reminder(Now.UtcDateTime.AddHours(24)), default));

        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task A_redelivered_reminder_carries_the_same_message_id_and_another_reminder_a_different_one()
    {
        var id = Guid.NewGuid();
        var closesAt = Now.UtcDateTime.AddHours(24);

        await Handler.HandleAsync(Reminder(closesAt, id: id), default);
        await Handler.HandleAsync(Reminder(closesAt, id: id), default);
        await Handler.HandleAsync(Reminder(closesAt), default);

        var ids = _sender.Sent.Select(m => m.MessageId).ToList();
        Assert.Equal($"end-reminder.{id:N}@fr-tech.pl", ids[0]);
        Assert.Equal(ids[0], ids[1]);
        Assert.NotEqual(ids[0], ids[2]);
    }

    [Fact]
    public async Task Dynamic_values_are_html_escaped_and_the_subject_stays_on_one_line()
    {
        _recipients.Current = new Recipient("anna@example.com", "<i>Anna</i>", "pl", true);

        await Handler.HandleAsync(Reminder(new DateTime(2026, 12, 15, 17, 0, 0, DateTimeKind.Utc), "<b>x</b>\r\nBcc: evil@example.com"), default);

        var message = _sender.Sent.Single();
        Assert.DoesNotContain('\n', message.Subject!);
        Assert.DoesNotContain('\r', message.Subject!);
        Assert.Contains("&lt;b&gt;x&lt;/b&gt; Bcc: evil@example.com", message.HtmlBody);
        Assert.DoesNotContain("<b>x</b>", message.HtmlBody);
        Assert.DoesNotContain("<i>Anna</i>", message.HtmlBody);
        Assert.Contains("<b>x</b> Bcc: evil@example.com", message.TextBody);
        Assert.Empty(message.Bcc);
    }

    private sealed class FakeRecipients(Recipient? current) : IRecipientDirectory
    {
        public Recipient? Current { get; set; } = current;

        public Exception? Failure { get; set; }

        public List<Guid> AskedFor { get; } = [];

        public Task<Recipient?> FindAsync(Guid userId, CancellationToken cancellationToken)
        {
            AskedFor.Add(userId);
            return Failure is null ? Task.FromResult(Current) : Task.FromException<Recipient?>(Failure);
        }
    }
}
