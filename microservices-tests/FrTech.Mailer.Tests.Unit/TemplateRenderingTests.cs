using Mailer.Contracts;
using Mailer.Core.Configuration;
using Mailer.Infrastructure.Mailbox;
using Mailer.Infrastructure.Mailbox.Handlers;
using Mailer.Infrastructure.Mailbox.Rendering;
using Mailer.Infrastructure.Mailbox.Sending;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MimeKit;

namespace FrTech.Mailer.Tests.Unit;

public class TemplateRenderingTests
{
    private readonly CapturingSender _sender = new();
    private readonly IEmailTemplateRenderer _renderer = new HandlebarsEmailTemplateRenderer(
        Options.Create(new EmailBrandingConfiguration { AppUrl = "https://fr-tech.pl" }),
        new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero)));

    private readonly IEmailComposer _composer = new EmailComposer(Options.Create(new MailboxConfiguration
    {
        SenderName = "FR-TECH", SenderAddress = "no-reply@fr-tech.pl",
    }));

    [Fact]
    public async Task Reset_email_uses_its_subject_and_shows_request_info_only_when_given()
    {
        var handler = new ResetPasswordEmailMailboxHandler(_renderer, _composer, _sender);
        await handler.HandleAsync(new ResetPasswordEmail(Guid.NewGuid(), "anna@example.com", "https://x/reset?token=t", TimeSpan.FromHours(1)), default);
        await handler.HandleAsync(new ResetPasswordEmail(Guid.NewGuid(), "anna@example.com", "https://x/reset?token=t", TimeSpan.FromHours(1), "Chrome · Windows"), default);

        Assert.Equal("Reset hasła – FR-TECH", _sender.Sent[0].Subject);
        Assert.Contains("60 minut", _sender.Sent[0].HtmlBody);
        Assert.DoesNotContain("Chrome · Windows", _sender.Sent[0].HtmlBody);
        Assert.Contains("Chrome · Windows", _sender.Sent[1].HtmlBody);
    }

    [Fact]
    public async Task User_content_is_escaped_in_html()
    {
        await new NotificationEmailMailboxHandler(_renderer, _composer, _sender).HandleAsync(
            new NotificationEmail(Guid.NewGuid(), "anna@example.com", "Od administratora", "Przerwa techniczna",
                "<script>alert(1)</script>", "https://fr-tech.pl/app", "Otwórz", UnsubscribeUrl: "https://fr-tech.pl/settings"), default);

        var message = _sender.Sent.Single();
        Assert.Equal("Przerwa techniczna – FR-TECH", message.Subject);
        Assert.DoesNotContain("<script>", message.HtmlBody);
        Assert.Contains("&lt;script&gt;", message.HtmlBody);
    }

    [Fact]
    public async Task English_emails_use_the_english_templates_subjects_and_durations()
    {
        await new ResetPasswordEmailMailboxHandler(_renderer, _composer, _sender).HandleAsync(
            new ResetPasswordEmail(Guid.NewGuid(), "anna@example.com", "https://x/r?token=t", TimeSpan.FromHours(1), Language: "EN"), default);
        await new NotificationEmailMailboxHandler(_renderer, _composer, _sender).HandleAsync(
            new NotificationEmail(Guid.NewGuid(), "anna@example.com", "From admin", "Hello", "Text", "https://x/app", "View",
                UnsubscribeUrl: "https://x/unsubscribe?token=u", Language: "en"), default);

        var (reset, notification) = (_sender.Sent[0], _sender.Sent[1]);
        Assert.Equal("Password reset – FR-TECH", reset.Subject);
        Assert.Contains("60 minutes", reset.HtmlBody);
        Assert.Contains("Hi,", notification.HtmlBody);
        Assert.Contains("https://x/unsubscribe?token=u", notification.TextBody);
        Assert.Contains("Manage e-mail notifications", notification.HtmlBody);

        foreach (var message in _sender.Sent)
        {
            Assert.DoesNotContain("Cześć", message.HtmlBody);
            Assert.DoesNotContain("{{", message.HtmlBody);
            Assert.DoesNotContain("{{", message.TextBody);
        }
    }

    [Fact]
    public async Task Unknown_language_falls_back_to_polish()
    {
        await new ResetPasswordEmailMailboxHandler(_renderer, _composer, _sender).HandleAsync(
            new ResetPasswordEmail(Guid.NewGuid(), "anna@example.com", "https://x/r?token=t", TimeSpan.FromHours(1), Language: "de"), default);

        Assert.Equal("Reset hasła – FR-TECH", _sender.Sent.Single().Subject);
    }
}
