using Mailer.Contracts;
using Mailer.Core.Configuration;
using Mailer.Infrastructure.Mailbox;
using Mailer.Infrastructure.Mailbox.Handlers;
using Mailer.Infrastructure.Mailbox.Rendering;
using Mailer.Infrastructure.Mailbox.Recipients;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Mailer.Tests.Unit;

public class AccountNoticeTests
{
    private readonly CapturingSender _sender = new();

    private AccountNoticeEmailMailboxHandler Handler => new(
        new HandlebarsEmailTemplateRenderer(Options.Create(new EmailBrandingConfiguration { AppUrl = "https://fr-tech.pl" }),
            new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero))),
        new EmailComposer(Options.Create(new MailboxConfiguration { SenderName = "FR-TECH", SenderAddress = "no-reply@fr-tech.pl" })),
        _sender,
        new FakeRecipientDirectory(),
        new FakeSignInCodeIssuer(),
        new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero)),
        NullLogger<AccountNoticeEmailMailboxHandler>.Instance);

    [Fact]
    public async Task Block_notice_shows_the_end_and_an_encoded_reason_in_polish()
    {
        await Handler.HandleAsync(new AccountNoticeEmail(Guid.NewGuid(), "anna@example.com", AccountNoticeKind.Blocked,
            BlockedUntil: new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc), Reason: "<b>spam</b>"), default);

        var message = _sender.Sent.Single();
        Assert.Equal("Konto zablokowane – FR-TECH", message.Subject);
        Assert.Contains("Twoje konto zostało zablokowane do", message.HtmlBody);
        Assert.Contains("Powód: &lt;b&gt;spam&lt;/b&gt;", message.HtmlBody);
        Assert.Contains("Powód: <b>spam</b>", message.TextBody);
        Assert.DoesNotContain("{{", message.HtmlBody);
    }

    [Theory]
    [InlineData(AccountNoticeKind.Unblocked, null, "Account unblocked – FR-TECH", "You can sign in again.")]
    [InlineData(AccountNoticeKind.RoleChanged, "Administrator", "Your role has changed – FR-TECH", "Your role is now: Administrator.")]
    [InlineData(AccountNoticeKind.Blocked, null, "Account blocked – FR-TECH", "blocked indefinitely")]
    public async Task Notices_are_written_in_english_for_english_users(AccountNoticeKind kind, string? role, string subject, string text)
    {
        await Handler.HandleAsync(new AccountNoticeEmail(Guid.NewGuid(), "anna@example.com", kind, Role: role, Language: "en"), default);

        var message = _sender.Sent.Single();
        Assert.Equal(subject, message.Subject);
        Assert.Contains(text, message.TextBody);
    }

    [Fact]
    public async Task Link_notices_have_a_button_and_say_how_long_the_link_works()
    {
        await Handler.HandleAsync(new AccountNoticeEmail(Guid.NewGuid(), "anna@example.com", AccountNoticeKind.PasswordSetLink,
            ActionUrl: "https://fr-tech.pl/reset-password?token=abc", ValidFor: TimeSpan.FromHours(1)), default);

        var message = _sender.Sent.Single();
        Assert.Equal("Ustaw hasło – FR-TECH", message.Subject);
        Assert.Contains("https://fr-tech.pl/reset-password?token=abc", message.HtmlBody);
        Assert.Contains("Link działa przez", message.TextBody);
        Assert.DoesNotContain("administrator", message.TextBody, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(AccountNoticeKind.TwoFactorEnabled, "Weryfikacja dwuetapowa włączona – FR-TECH")]
    [InlineData(AccountNoticeKind.TwoFactorDisabled, "Weryfikacja dwuetapowa wyłączona – FR-TECH")]
    [InlineData(AccountNoticeKind.RecoveryCodesRenewed, "Utworzono nowe kody zapasowe – FR-TECH")]
    [InlineData(AccountNoticeKind.AccountDeactivated, "Konto dezaktywowane – FR-TECH")]
    public async Task Security_notices_say_what_to_do_when_it_was_not_you(AccountNoticeKind kind, string subject)
    {
        await Handler.HandleAsync(new AccountNoticeEmail(Guid.NewGuid(), "anna@example.com", kind,
            SecurityUrl: "https://fr-tech.pl/forgot-password"), default);

        var message = _sender.Sent.Single();
        Assert.Equal(subject, message.Subject);
        Assert.Contains("Jeśli to nie Ty, od razu zresetuj hasło: https://fr-tech.pl/forgot-password", message.TextBody);
    }

    [Theory]
    [InlineData(AccountNoticeKind.PasswordChanged, "pl", "Hasło do Twojego konta zostało zmienione – FR-TECH", "Przeglądarka: Chrome, Windows", "Kiedy:")]
    [InlineData(AccountNoticeKind.TwoFactorDisableExecuted, "pl", "Weryfikacja dwuetapowa została wyłączona – FR-TECH", "Przeglądarka: Chrome, Windows", "Kiedy:")]
    [InlineData(AccountNoticeKind.PasswordChanged, "en", "The password of your account was changed – FR-TECH", "Browser: Chrome, Windows", "When:")]
    public async Task Compact_notices_have_facts_and_a_not_me_button_without_the_greeting(AccountNoticeKind kind, string language,
        string subject, string browserFact, string whenFact)
    {
        await Handler.HandleAsync(new AccountNoticeEmail(Guid.NewGuid(), "anna@example.com", kind, Language: language,
            SecurityUrl: "https://fr-tech.pl/forgot-password", Browser: "Chrome", Os: "Windows"), default);

        var message = _sender.Sent.Single();
        Assert.Equal(subject, message.Subject);
        Assert.Contains(browserFact, message.TextBody);
        Assert.Contains(whenFact, message.TextBody);
        Assert.Contains("https://fr-tech.pl/forgot-password", message.TextBody);
        Assert.DoesNotContain("Cześć", message.TextBody);
        Assert.DoesNotContain("font-size:28px", message.HtmlBody);
        Assert.Contains("font-size:22px", message.HtmlBody);
        Assert.DoesNotContain("Jeśli przycisk nie działa", message.HtmlBody);
    }

    [Fact]
    public async Task Compact_notice_without_a_known_browser_lists_only_the_moment()
    {
        await Handler.HandleAsync(new AccountNoticeEmail(Guid.NewGuid(), "anna@example.com", AccountNoticeKind.PasswordChanged), default);

        var text = _sender.Sent.Single().TextBody;
        Assert.DoesNotContain("Przeglądarka", text);
        Assert.Contains("Kiedy:", text);
        Assert.Contains("Przycisk \"To nie ja\" działa jeden raz", text);
    }

    [Fact]
    public async Task Email_change_notices_name_the_other_address_and_deletion_its_date()
    {
        await Handler.HandleAsync(new AccountNoticeEmail(Guid.NewGuid(), "old@example.com", AccountNoticeKind.EmailChanged,
            Detail: "new@example.com", Language: "en"), default);
        await Handler.HandleAsync(new AccountNoticeEmail(Guid.NewGuid(), "anna@example.com", AccountNoticeKind.AccountDeletionScheduled,
            Date: new DateTime(2027, 1, 7, 12, 0, 0, DateTimeKind.Utc)), default);

        Assert.Contains("Your account now uses new@example.com", _sender.Sent[0].TextBody);
        Assert.Contains("zostanie trwale usunięte", _sender.Sent[1].TextBody);
        Assert.Contains("2027", _sender.Sent[1].TextBody);
    }

    [Theory]
    [InlineData("delete", "Potwierdź usunięcie konta – FR-TECH")]
    [InlineData("deactivate", "Potwierdź dezaktywację konta – FR-TECH")]
    public async Task Account_action_link_names_the_action(string action, string subject)
    {
        await Handler.HandleAsync(new AccountNoticeEmail(Guid.NewGuid(), "anna@example.com", AccountNoticeKind.AccountActionConfirm,
            ActionUrl: "https://fr-tech.pl/confirm-account-action?token=x", ValidFor: TimeSpan.FromHours(1), Detail: action), default);

        Assert.Equal(subject, _sender.Sent.Single().Subject);
    }

    /// <summary>
    /// A long address (or any long string without spaces) in a paragraph must not widen the message on a 320 px phone:
    /// the card cell wraps it with inline styles, so it also works in clients that drop the <c>&lt;style&gt;</c> block.
    /// </summary>
    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public async Task A_long_address_wraps_inside_the_card_in_every_kind_of_notice(string language)
    {
        foreach (var (name, make) in AccountNoticeGoldenTests.Cases)
        {
            var html = (await AccountNoticeGoldenTests.RenderAsync(make(language))).Split("===== TEXT =====")[0];
            var card = html[html.IndexOf("class=\"card\"", StringComparison.Ordinal)..];
            card = card[..card.IndexOf('>', StringComparison.Ordinal)];
            Assert.True(card.Contains("overflow-wrap:anywhere") && card.Contains("word-break:break-word") && card.Contains("word-wrap:break-word"),
                $"{name}.{language}: the card cell has no wrapping styles: {card}");
        }
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public async Task A_long_address_is_written_whole_into_the_paragraph(string language)
    {
        const string address = "abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuv@example.com";
        var html = await AccountNoticeGoldenTests.RenderAsync(AccountNoticeGoldenTests.Notice(
            AccountNoticeKind.EmailChanged, language, detail: address));

        Assert.Contains($"<p style=\"margin:16px 0 0\">", html);
        Assert.Contains(address, html);
    }
}
