using Mailer.Contracts;
using Mailer.Core.Configuration;
using Mailer.Infrastructure.Mailbox;
using Mailer.Infrastructure.Mailbox.Handlers;
using Mailer.Infrastructure.Mailbox.Recipients;
using Mailer.Infrastructure.Mailbox.Rendering;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Mailer.Tests.Unit;

/// <summary>
/// D1: the mails of the delayed two-step switch-off. The link is asked from Identity when the mail is sent (never in the message),
/// a mail without a live link is dropped, the secret link is not rewritten by click tracking, and the final mail has no link.
/// </summary>
public class TwoFactorDisableMailTests
{
    private static readonly DateTime Deadline = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
    private static readonly string Token = new('B', 43);

    private static (AccountNoticeEmailMailboxHandler Handler, CapturingSender Sender, FakeSignInCodeIssuer Issuer) Create(bool link = true)
    {
        var sender = new CapturingSender();
        var issuer = new FakeSignInCodeIssuer { Email = "anna@example.com" };
        if (link)
        {
            issuer.DisableLink = new IssuedDisableLink(new Uri($"https://fr-tech.pl/not-me#token={Token}"), "anna@example.com", "pl",
                AccountNoticeGoldenTests.Clock.UtcDateTime.AddDays(7));
        }

        var time = new FakeTimeProvider(AccountNoticeGoldenTests.Clock);
        var handler = new AccountNoticeEmailMailboxHandler(
            new HandlebarsEmailTemplateRenderer(Options.Create(new EmailBrandingConfiguration { AppUrl = "https://fr-tech.pl" }), time),
            new EmailComposer(Options.Create(new MailboxConfiguration { SenderName = "FR-TECH", SenderAddress = "no-reply@fr-tech.pl" })),
            sender, new FakeRecipientDirectory(new Recipient("anna@example.com", "pl", true)), issuer, time,
            NullLogger<AccountNoticeEmailMailboxHandler>.Instance);
        return (handler, sender, issuer);
    }

    private static AccountNoticeEmail Notice(AccountNoticeKind kind, string? actionUrl = null) =>
        AccountNoticeGoldenTests.Notice(kind, "pl", date: Deadline, actionUrl: actionUrl);

    [Theory]
    [InlineData(AccountNoticeKind.TwoFactorDisableLink)]
    [InlineData(AccountNoticeKind.TwoFactorDisableStarted)]
    [InlineData(AccountNoticeKind.TwoFactorDisableReminderHalf)]
    [InlineData(AccountNoticeKind.TwoFactorDisableReminderFinal)]
    public async Task The_link_is_asked_from_Identity_at_send_time_and_goes_into_the_button_untracked(AccountNoticeKind kind)
    {
        var (handler, sender, issuer) = Create();

        await handler.HandleAsync(Notice(kind), default);

        Assert.Single(issuer.DisableLinkRequests);
        var mail = sender.Sent.Single();
        Assert.Contains($"https://fr-tech.pl/not-me#token={Token}", mail.HtmlBody);
        Assert.Equal("no", mail.Headers["X-Mailgun-Track-Clicks"]);
    }

    [Theory]
    [InlineData(AccountNoticeKind.TwoFactorDisableLink)]
    [InlineData(AccountNoticeKind.TwoFactorDisableStarted)]
    [InlineData(AccountNoticeKind.TwoFactorDisableReminderHalf)]
    [InlineData(AccountNoticeKind.TwoFactorDisableReminderFinal)]
    public async Task A_mail_without_a_link_from_Identity_is_not_sent(AccountNoticeKind kind)
    {
        var (handler, sender, _) = Create(link: false);

        await handler.HandleAsync(Notice(kind), default);

        Assert.Empty(sender.Sent);
    }

    [Fact]
    public async Task A_link_for_another_address_is_not_sent()
    {
        var (handler, sender, _) = Create();

        await handler.HandleAsync(Notice(AccountNoticeKind.TwoFactorDisableStarted) with { Email = "other@example.com" }, default);

        Assert.Empty(sender.Sent);
    }

    [Fact]
    public async Task A_link_a_message_carries_is_ignored_in_favour_of_the_one_of_Identity()
    {
        var (handler, sender, _) = Create();

        await handler.HandleAsync(Notice(AccountNoticeKind.TwoFactorDisableStarted, "https://evil.example/x#token=zzz"), default);

        var html = sender.Sent.Single().HtmlBody;
        Assert.DoesNotContain("evil.example", html);
        Assert.Contains("fr-tech.pl/not-me", html);
    }

    [Fact]
    public async Task The_disabled_mail_has_no_link_and_does_not_ask_Identity()
    {
        var (handler, sender, issuer) = Create();

        await handler.HandleAsync(Notice(AccountNoticeKind.TwoFactorDisableExecuted), default);

        Assert.Empty(issuer.DisableLinkRequests);
        Assert.DoesNotContain("not-me", sender.Sent.Single().HtmlBody);
        Assert.False(sender.Sent.Single().Headers.Contains("X-Mailgun-Track-Clicks"));
    }

    [Fact]
    public async Task A_reminder_without_a_deadline_fails_loudly()
    {
        var (handler, _, _) = Create();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(AccountNoticeGoldenTests.Notice(AccountNoticeKind.TwoFactorDisableReminderHalf, "pl"), default));
    }
}
