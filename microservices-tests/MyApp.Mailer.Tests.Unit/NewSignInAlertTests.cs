using Mailer.Contracts;
using Mailer.Core.Configuration;
using Mailer.Infrastructure.Mailbox;
using Mailer.Infrastructure.Mailbox.Handlers;
using Mailer.Infrastructure.Mailbox.Rendering;
using Mailer.Infrastructure.Mailbox.Sending;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MimeKit;

namespace MyApp.Mailer.Tests.Unit;

/// <summary>The "new sign-in" alert (docs/ARCHITECTURE.md § 3.2 D-U10): content, zone, Message-ID and failure behaviour.</summary>
public class NewSignInAlertTests
{
    private const string SessionsUrl = "https://fr-tech.pl/app/settings/security";
    private const string ForgotUrl = "https://fr-tech.pl/forgot-password";
    private static readonly Guid AlertId = Guid.Parse("0193a1b2-0000-7000-8000-000000000001");
    private readonly CapturingSender _sender = new();

    private AccountNoticeEmailMailboxHandler Handler(IEmailSender? sender = null) => new(
        new HandlebarsEmailTemplateRenderer(Options.Create(new EmailBrandingConfiguration { AppUrl = "https://fr-tech.pl" }),
            new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero))),
        new EmailComposer(Options.Create(new MailboxConfiguration { SenderName = "FR-TECH", SenderAddress = "no-reply@fr-tech.pl" })),
        sender ?? _sender);

    private static AccountNoticeEmail Alert(DateTime? date = null, string language = "pl", string name = "Anna",
        string? browser = "Chrome", string? os = "Windows", string? actionUrl = SessionsUrl, Guid? id = null) =>
        new(id ?? AlertId, "anna@example.com", name, AccountNoticeKind.NewSignIn, Language: language,
            ActionUrl: actionUrl, Date: date ?? new DateTime(2026, 12, 15, 17, 0, 0, DateTimeKind.Utc), SecurityUrl: ForgotUrl,
            Browser: browser, Os: os);

    [Fact]
    public async Task Polish_alert_has_the_winter_zone_the_sessions_button_and_the_reset_link()
    {
        // 17:00 UTC in December = 18:00 CET.
        await Handler().HandleAsync(Alert(), default);

        var message = _sender.Sent.Single();
        Assert.Equal("anna@example.com", message.To.Mailboxes.Single().Address);
        Assert.Equal("Nowe logowanie na Twoje konto – FR-TECH", message.Subject);
        foreach (var body in new[] { Assert.IsType<string>(message.TextBody), Assert.IsType<string>(message.HtmlBody) })
        {
            Assert.Contains("Zalogowano się na Twoje konto z nowej przeglądarki: 15 grudnia 2026, 18:00 (czas polski, CET).", body);
            Assert.Contains("Przeglądarka: Chrome, system: Windows.", body);
            Assert.Contains("Jeśli to nie Ty, zresetuj hasło i zakończ nieznane sesje.", body);
            Assert.Contains("Jeśli to Ty, nic nie musisz robić.", body);
            Assert.Contains("Cześć Anna,", body);
            Assert.DoesNotContain("{{", body);
            Assert.True(body.IndexOf("Sprawdź aktywne sesje", StringComparison.Ordinal)
                < body.IndexOf("Jeśli to Ty", StringComparison.Ordinal));
            Assert.True(body.IndexOf("Jeśli to Ty", StringComparison.Ordinal)
                < body.IndexOf("Jeśli to nie Ty", StringComparison.Ordinal));
        }

        Assert.Contains($"Sprawdź aktywne sesje: {SessionsUrl}", message.TextBody);
        Assert.Contains($"Zresetuj hasło: {ForgotUrl}", message.TextBody);
        Assert.Contains($"href=\"{SessionsUrl}\"", message.HtmlBody);
        Assert.Contains($"href=\"{ForgotUrl}\"", message.HtmlBody);
        // The sentence is bold, so the warning does not rest on colour.
        Assert.Contains("<strong>Jeśli to nie Ty, zresetuj hasło i zakończ nieznane sesje.</strong>", message.HtmlBody);
        Assert.Contains("niezależnie od ustawień powiadomień", message.TextBody);
    }

    [Fact]
    public async Task English_alert_names_the_summer_zone()
    {
        // 16:00 UTC in July = 18:00 CEST.
        await Handler().HandleAsync(Alert(new DateTime(2027, 7, 15, 16, 0, 0, DateTimeKind.Utc), "en"), default);

        var message = _sender.Sent.Single();
        Assert.Equal("New sign-in to your account – FR-TECH", message.Subject);
        Assert.Contains("Your account was signed in from a new browser: 15 July 2027, 18:00 (Polish time, CEST).", message.TextBody);
        Assert.Contains("Browser: Chrome, system: Windows.", message.TextBody);
        Assert.Contains($"Review active sessions: {SessionsUrl}", message.TextBody);
        Assert.Contains($"Reset password: {ForgotUrl}", message.TextBody);
        Assert.Contains("Hi Anna,", message.TextBody);
    }

    [Theory]
    [InlineData("pl", 7, "18:00 (czas polski, CEST)")]
    [InlineData("en", 12, "18:00 (Polish time, CET)")]
    public async Task Both_versions_render_the_other_season(string language, int month, string expected)
    {
        var utcHour = month == 7 ? 16 : 17;
        await Handler().HandleAsync(Alert(new DateTime(2026, month, 15, utcHour, 0, 0, DateTimeKind.Utc), language), default);

        var message = Assert.Single(_sender.Sent);
        Assert.Contains(expected, message.HtmlBody);
        Assert.Contains(expected, message.TextBody);
        Assert.Contains($"lang=\"{language}\"", message.HtmlBody);
    }

    [Fact]
    public async Task The_alert_is_a_security_mail_without_an_unsubscribe_link_or_anything_that_signs_in_or_out()
    {
        await Handler().HandleAsync(Alert(), default);

        var message = _sender.Sent.Single();
        Assert.DoesNotContain("Zarządzaj powiadomieniami", message.TextBody);
        Assert.DoesNotContain("Zarządzaj powiadomieniami", message.HtmlBody);
        Assert.DoesNotContain("unsubscribe", message.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", message.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("83.24.10.7", message.TextBody);
        // The only links are the sessions page, the reset page and the brand's own address.
        var urls = System.Text.RegularExpressions.Regex.Matches(Assert.IsType<string>(message.TextBody), @"https?://\S+").Select(m => m.Value.TrimEnd('.', ',')).Distinct();
        Assert.All(urls, url => Assert.Contains(url, new[] { SessionsUrl, ForgotUrl, "https://fr-tech.pl" }));
    }

    [Fact]
    public async Task The_preheader_does_not_repeat_the_date_or_the_device()
    {
        await Handler().HandleAsync(Alert(), default);

        var html = Assert.IsType<string>(_sender.Sent.Single().HtmlBody);
        var start = html.IndexOf("mso-hide:all\">", StringComparison.Ordinal) + "mso-hide:all\">".Length;
        var preheader = html[start..html.IndexOf("</div>", start, StringComparison.Ordinal)];
        Assert.Equal("Zalogowano się z nowej przeglądarki. Sprawdź, czy to Ty.", preheader);
    }

    [Theory]
    [InlineData("Chrome", null)]
    [InlineData(null, "Windows")]
    [InlineData(null, null)]
    [InlineData("", "")]
    public async Task The_device_line_is_left_out_unless_both_the_browser_and_the_system_are_known(string? browser, string? os)
    {
        await Handler().HandleAsync(Alert(browser: browser, os: os), default);

        var message = _sender.Sent.Single();
        Assert.DoesNotContain("Przeglądarka:", message.TextBody);
        Assert.DoesNotContain("Przeglądarka:", message.HtmlBody);
        Assert.Contains("z nowej przeglądarki: 15 grudnia 2026", message.TextBody);
    }

    [Fact]
    public async Task A_missing_name_gives_a_greeting_without_it()
    {
        await Handler().HandleAsync(Alert(name: " "), default);

        Assert.Contains("Cześć,", _sender.Sent.Single().TextBody);
    }

    [Fact]
    public async Task Markup_in_the_values_is_encoded_in_the_html_version()
    {
        await Handler().HandleAsync(Alert(name: "<i>Ann</i>", browser: "<b>Chrome</b>", os: "Win&dows"), default);

        var message = _sender.Sent.Single();
        Assert.Contains("Cześć &lt;i&gt;Ann&lt;/i&gt;,", message.HtmlBody);
        Assert.Contains("Przeglądarka: &lt;b&gt;Chrome&lt;/b&gt;, system: Win&amp;dows.", message.HtmlBody);
        Assert.DoesNotContain("<b>Chrome</b>", message.HtmlBody);
    }

    // --- M2: Message-ID ---

    [Fact]
    public async Task The_message_id_is_stable_per_session_so_a_second_copy_can_be_recognised()
    {
        await Handler().HandleAsync(Alert(), default);
        await Handler().HandleAsync(Alert(), default);
        await Handler().HandleAsync(Alert(id: Guid.CreateVersion7()), default);

        Assert.Equal($"new-sign-in.{AlertId:N}@fr-tech.pl", _sender.Sent[0].MessageId);
        Assert.Equal(_sender.Sent[0].MessageId, _sender.Sent[1].MessageId);
        Assert.NotEqual(_sender.Sent[0].MessageId, _sender.Sent[2].MessageId);
    }

    [Fact]
    public async Task Other_notices_keep_the_generated_message_id()
    {
        await Handler().HandleAsync(new AccountNoticeEmail(AlertId, "anna@example.com", "Anna", AccountNoticeKind.Unblocked), default);

        Assert.DoesNotContain("new-sign-in", _sender.Sent.Single().MessageId);
    }

    // --- M3: failures ---

    [Fact]
    public async Task A_failing_send_throws_so_the_message_is_retried_and_the_retry_sends_one_copy_with_the_same_id()
    {
        var sender = new FlakySender();

        await Assert.ThrowsAsync<IOException>(() => Handler(sender).HandleAsync(Alert(), default));
        await Handler(sender).HandleAsync(Alert(), default);

        var sent = Assert.Single(sender.Sent);
        Assert.Equal($"new-sign-in.{AlertId:N}@fr-tech.pl", sent.MessageId);
        Assert.Equal(2, sender.Attempts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task An_alert_without_the_sessions_link_is_an_error_not_a_mail_without_a_button(string? actionUrl)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Handler().HandleAsync(Alert(actionUrl: actionUrl), default));

        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task An_alert_without_a_date_is_an_error()
    {
        var message = Alert() with { Date = null };

        await Assert.ThrowsAsync<InvalidOperationException>(() => Handler().HandleAsync(message, default));

        Assert.Empty(_sender.Sent);
    }

    private sealed class FlakySender : IEmailSender
    {
        public int Attempts { get; private set; }
        public List<MimeMessage> Sent { get; } = [];

        public Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
        {
            if (++Attempts == 1)
            {
                throw new IOException("SMTP connection dropped");
            }

            Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}
