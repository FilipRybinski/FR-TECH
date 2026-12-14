using Mailer.Contracts;
using Mailer.Core.Configuration;
using Mailer.Infrastructure.Mailbox;
using Mailer.Infrastructure.Mailbox.Handlers;
using Mailer.Infrastructure.Mailbox.Rendering;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MyApp.Mailer.Tests.Unit;

public class CollectionEndReminderTests
{
    private const string PanelUrl = "https://fr-tech.pl/app/photo-drop/0193a1b2-0000-7000-8000-000000000001";
    private readonly CapturingSender _sender = new();

    private CollectionEndReminderEmailMailboxHandler Handler => new(
        new HandlebarsEmailTemplateRenderer(Options.Create(new EmailBrandingConfiguration { AppUrl = "https://fr-tech.pl" }),
            new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero))),
        new EmailComposer(Options.Create(new MailboxConfiguration { SenderName = "FR-TECH", SenderAddress = "no-reply@fr-tech.pl" })),
        _sender);

    [Fact]
    public async Task Polish_reminder_has_the_name_the_zoned_deadline_and_the_panel_link()
    {
        // 17:00 UTC in December = 18:00 CET.
        await Handler.HandleAsync(new CollectionEndReminderEmail(Guid.NewGuid(), "anna@example.com", "Anna", "Wesele Ani i Tomka",
            new DateTime(2026, 12, 15, 17, 0, 0, DateTimeKind.Utc), PanelUrl), default);

        var message = _sender.Sent.Single();
        Assert.Equal("Zbiórka »Wesele Ani i Tomka« kończy się za 24 h – FR-TECH", message.Subject);
        Assert.Contains("kończy się 15 grudnia 2026, 18:00 (czas polski, CET)", message.TextBody);
        Assert.Contains("kończy się 15 grudnia 2026, 18:00 (czas polski, CET)", message.HtmlBody);
        Assert.Contains($"Otwórz panel zbiórki: {PanelUrl}", message.TextBody);
        Assert.Contains($"href=\"{PanelUrl}\"", message.HtmlBody);
        Assert.Contains("Panel wymaga zalogowania", message.TextBody);
        Assert.Contains("Wyłączysz je w panelu zbiórki.", message.TextBody);
        Assert.DoesNotContain("{{", message.HtmlBody);
        Assert.DoesNotContain("{{", message.TextBody);
        Assert.DoesNotContain("token", message.HtmlBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task English_reminder_names_the_summer_zone_for_a_summer_deadline()
    {
        // 16:00 UTC in July = 18:00 CEST.
        await Handler.HandleAsync(new CollectionEndReminderEmail(Guid.NewGuid(), "anna@example.com", "Anna", "Wedding",
            new DateTime(2027, 7, 15, 16, 0, 0, DateTimeKind.Utc), PanelUrl, "en"), default);

        var message = _sender.Sent.Single();
        Assert.Equal("Your collection “Wedding” ends in 24 hours – FR-TECH", message.Subject);
        Assert.Contains("ends on 15 July 2027, 18:00 (Polish time, CEST)", message.TextBody);
        Assert.Contains("Open collection panel", message.HtmlBody);
        Assert.Contains("You can turn it off in the collection panel.", message.TextBody);
    }

    [Fact]
    public async Task Dynamic_values_are_html_escaped_and_the_subject_stays_on_one_line()
    {
        await Handler.HandleAsync(new CollectionEndReminderEmail(Guid.NewGuid(), "anna@example.com", "<i>Anna</i>", "<b>x</b>\r\nBcc: evil@example.com",
            new DateTime(2026, 12, 15, 17, 0, 0, DateTimeKind.Utc), PanelUrl), default);

        var message = _sender.Sent.Single();
        Assert.DoesNotContain('\n', message.Subject!);
        Assert.DoesNotContain('\r', message.Subject!);
        Assert.Contains("&lt;b&gt;x&lt;/b&gt; Bcc: evil@example.com", message.HtmlBody);
        Assert.DoesNotContain("<b>x</b>", message.HtmlBody);
        Assert.DoesNotContain("<i>Anna</i>", message.HtmlBody);
        Assert.Contains("<b>x</b> Bcc: evil@example.com", message.TextBody);
        Assert.Empty(message.Bcc);
    }
}
