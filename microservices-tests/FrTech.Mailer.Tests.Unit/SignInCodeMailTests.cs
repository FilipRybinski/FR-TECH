using Mailer.Contracts;
using Mailer.Core.Configuration;
using Mailer.Infrastructure.Mailbox;
using Mailer.Infrastructure.Mailbox.Handlers;
using Mailer.Infrastructure.Mailbox.Rendering;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Mailer.Tests.Unit;

/// <summary>The sign-in code mail: the code is fetched from Identity at the moment of sending, never carried by the message.</summary>
public class SignInCodeMailTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.Parse("0193a1b2-0000-7000-8000-0000000000aa");
    private readonly CapturingSender _sender = new();
    private readonly FakeSignInCodeIssuer _issuer = new();
    private readonly FakeTimeProvider _clock = new(Now);

    private AccountNoticeEmailMailboxHandler Handler => new(
        new HandlebarsEmailTemplateRenderer(Options.Create(new EmailBrandingConfiguration { AppUrl = "https://fr-tech.pl" }), _clock),
        new EmailComposer(Options.Create(new MailboxConfiguration { SenderName = "FR-TECH", SenderAddress = "no-reply@fr-tech.pl" })),
        _sender,
        new FakeRecipientDirectory(),
        _issuer,
        _clock,
        NullLogger<AccountNoticeEmailMailboxHandler>.Instance);

    private static AccountNoticeEmail Request(DateTime? expiresAt) =>
        new(Guid.NewGuid(), "anna@example.com", AccountNoticeKind.SignInCode, Language: "pl", UserId: UserId, ExpiresAt: expiresAt);

    [Fact]
    public async Task The_code_comes_from_identity_and_the_mail_shows_the_time_that_is_left()
    {
        _issuer.ExpiresAt = Now.UtcDateTime.AddMinutes(7);
        var request = Request(Now.UtcDateTime.AddMinutes(10));
        await Handler.HandleAsync(request, default);

        var mail = Assert.Single(_sender.Sent);
        Assert.Contains("042917", mail.HtmlBody);
        Assert.Contains("7 min", mail.TextBody);
        Assert.DoesNotContain("10 min", mail.TextBody);
        var asked = Assert.Single(_issuer.Asked);
        Assert.Equal(((Guid?)UserId, request.Id), asked);
    }

    [Fact]
    public async Task A_code_that_expired_at_Identity_is_not_sent()
    {
        _issuer.ExpiresAt = Now.UtcDateTime;
        await Handler.HandleAsync(Request(Now.UtcDateTime.AddMinutes(5)), default);
        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task A_code_addressed_to_a_different_recipient_is_not_sent()
    {
        _issuer.Email = "other@example.com";
        await Handler.HandleAsync(Request(Now.UtcDateTime.AddMinutes(5)), default);
        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task An_expired_request_sends_nothing_and_asks_identity_for_nothing()
    {
        await Handler.HandleAsync(Request(Now.UtcDateTime.AddSeconds(-1)), default);

        Assert.Empty(_sender.Sent);
        Assert.Empty(_issuer.Asked);
    }

    [Fact]
    public async Task When_identity_makes_no_code_nothing_is_sent()
    {
        _issuer.Code = null;

        await Handler.HandleAsync(Request(Now.UtcDateTime.AddMinutes(5)), default);

        Assert.Empty(_sender.Sent);
        Assert.Single(_issuer.Asked);
    }

    [Fact]
    public async Task A_failure_of_identity_is_not_swallowed_so_the_message_is_retried()
    {
        _issuer.Failure = new InvalidOperationException("Identity is down");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Handler.HandleAsync(Request(Now.UtcDateTime.AddMinutes(5)), default));

        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task A_request_without_the_expiry_fails_loudly()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Handler.HandleAsync(Request(null), default));
    }

    [Fact]
    public async Task A_request_without_an_account_sends_only_when_identity_issues_the_code()
    {
        var request = Request(Now.UtcDateTime.AddMinutes(10)) with { UserId = null };
        _issuer.Code = null;
        await Handler.HandleAsync(request, default);
        Assert.Empty(_sender.Sent);
        Assert.Equal(((Guid?)null, request.Id), Assert.Single(_issuer.Asked));

        _issuer.Code = "042917";
        await Handler.HandleAsync(request, default);
        var mail = Assert.Single(_sender.Sent);
        Assert.Contains("założymy je po wpisaniu kodu.", mail.TextBody);
        Assert.Contains("042917", mail.TextBody);
        Assert.DoesNotContain("042917", mail.Subject);
    }

    [Fact]
    public void The_message_contract_has_no_member_that_could_carry_the_code()
    {
        var names = typeof(AccountNoticeEmail).GetProperties().Select(p => p.Name).ToArray();

        Assert.DoesNotContain("Code", names);
        Assert.DoesNotContain("SignInCode", names);
    }
}
