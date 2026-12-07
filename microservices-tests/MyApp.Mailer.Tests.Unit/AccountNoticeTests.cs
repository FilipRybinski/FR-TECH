using Mailer.Contracts;
using Mailer.Core.Configuration;
using Mailer.Infrastructure.Mailbox;
using Mailer.Infrastructure.Mailbox.Handlers;
using Mailer.Infrastructure.Mailbox.Rendering;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MyApp.Mailer.Tests.Unit;

public class AccountNoticeTests
{
    private readonly CapturingSender _sender = new();

    private AccountNoticeEmailMailboxHandler Handler => new(
        new HandlebarsEmailTemplateRenderer(Options.Create(new EmailBrandingConfiguration { AppUrl = "https://fr-tech.pl" }),
            new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero))),
        new EmailComposer(Options.Create(new MailboxConfiguration { SenderName = "FR-TECH", SenderAddress = "no-reply@fr-tech.pl" })),
        _sender);

    [Fact]
    public async Task Block_notice_shows_the_end_and_an_encoded_reason_in_polish()
    {
        await Handler.HandleAsync(new AccountNoticeEmail(Guid.NewGuid(), "anna@example.com", "Anna", AccountNoticeKind.Blocked,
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
        await Handler.HandleAsync(new AccountNoticeEmail(Guid.NewGuid(), "anna@example.com", "Anna", kind, Role: role, Language: "en"), default);

        var message = _sender.Sent.Single();
        Assert.Equal(subject, message.Subject);
        Assert.Contains(text, message.TextBody);
    }
}
