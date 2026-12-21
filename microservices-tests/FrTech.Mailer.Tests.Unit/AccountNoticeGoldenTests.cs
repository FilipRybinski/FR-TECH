using System.Runtime.CompilerServices;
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
/// Every account notice (all kinds and their variants) in Polish and in English, compared with the files in
/// <c>Golden/AccountNotice</c>: subject, recipient, Message-ID, HTML and text. The files were recorded from the handler
/// before its texts moved to resources (docs/ARCHITECTURE.md § 3.2 D-U10), so a text or markup change shows up as a diff.
/// After an intended change run with <c>UPDATE_GOLDEN=1</c> and review the diff of the files.
/// </summary>
public class AccountNoticeGoldenTests
{
    private const string SessionsUrl = "https://fr-tech.pl/app/settings/security";
    private const string ForgotUrl = "https://fr-tech.pl/forgot-password";
    private const string LinkUrl = "https://fr-tech.pl/action?token=abc&next=1";
    private static readonly Guid MessageId = Guid.Parse("0193a1b2-0000-7000-8000-000000000001");
    private static readonly Guid UserId = Guid.Parse("0193a1b2-0000-7000-8000-0000000000aa");
    internal static readonly DateTimeOffset Clock = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Moment = new(2026, 12, 15, 17, 0, 0, DateTimeKind.Utc);

    internal static AccountNoticeEmail Notice(AccountNoticeKind kind, string language,
        DateTime? blockedUntil = null, string? reason = null, string? role = null, string? actionUrl = null,
        TimeSpan? validFor = null, DateTime? date = null, string? detail = null, string? securityUrl = null,
        string? browser = null, string? os = null, Guid? userId = null, DateTime? expiresAt = null) =>
        new(MessageId, "anna@example.com", kind, blockedUntil, reason, role, language, actionUrl, validFor, date, detail,
            securityUrl, browser, os, userId, expiresAt);

    /// <summary>Every kind and each variant of it that changes the wording or the markup.</summary>
    public static readonly IReadOnlyDictionary<string, Func<string, AccountNoticeEmail>> Cases =
        new SortedDictionary<string, Func<string, AccountNoticeEmail>>
        {
            ["Blocked-until-with-reason"] = l => Notice(AccountNoticeKind.Blocked, l,
                blockedUntil: new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc), reason: "<b>spam</b> & \"x\" 'y'"),
            ["Blocked-until-no-reason"] = l => Notice(AccountNoticeKind.Blocked, l,
                blockedUntil: new DateTime(2026, 7, 1, 9, 30, 0, DateTimeKind.Utc)),
            ["Blocked-indefinitely"] = l => Notice(AccountNoticeKind.Blocked, l),
            ["Unblocked"] = l => Notice(AccountNoticeKind.Unblocked, l),
            ["RoleChanged-administrator"] = l => Notice(AccountNoticeKind.RoleChanged, l, role: "Administrator"),
            ["RoleChanged-user"] = l => Notice(AccountNoticeKind.RoleChanged, l, role: "User"),
            ["PasswordSetLink"] = l => Notice(AccountNoticeKind.PasswordSetLink, l, actionUrl: LinkUrl, validFor: TimeSpan.FromHours(1)),
            ["PasswordSetLink-no-validity"] = l => Notice(AccountNoticeKind.PasswordSetLink, l, actionUrl: LinkUrl),
            ["PasswordChanged"] = l => Notice(AccountNoticeKind.PasswordChanged, l, securityUrl: ForgotUrl),
            ["PasswordChanged-no-link"] = l => Notice(AccountNoticeKind.PasswordChanged, l),
            // Mockup d3 with a browser: the change was made by a browser request (settings or the reset link).
            ["PasswordChanged-with-browser"] = l => Notice(AccountNoticeKind.PasswordChanged, l, userId: UserId, securityUrl: ForgotUrl,
                browser: "Chrome", os: "Windows"),
            ["EmailChangeConfirm"] = l => Notice(AccountNoticeKind.EmailChangeConfirm, l, actionUrl: LinkUrl,
                validFor: TimeSpan.FromMinutes(30), detail: "new@example.com"),
            ["EmailChangeRequested"] = l => Notice(AccountNoticeKind.EmailChangeRequested, l, detail: "new@example.com",
                securityUrl: ForgotUrl),
            ["EmailChanged"] = l => Notice(AccountNoticeKind.EmailChanged, l, detail: "new@example.com", securityUrl: ForgotUrl),
            // A very long address must wrap inside the card (the layout test checks the wrapping styles in the markup).
            ["EmailChanged-long-address"] = l => Notice(AccountNoticeKind.EmailChanged, l,
                detail: "abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuv@example.com", securityUrl: ForgotUrl),
            ["TwoFactorEnabled"] = l => Notice(AccountNoticeKind.TwoFactorEnabled, l, securityUrl: ForgotUrl),
            ["TwoFactorDisabled"] = l => Notice(AccountNoticeKind.TwoFactorDisabled, l, securityUrl: ForgotUrl),
            ["RecoveryCodesRenewed"] = l => Notice(AccountNoticeKind.RecoveryCodesRenewed, l, securityUrl: ForgotUrl),
            ["AccountDeactivated"] = l => Notice(AccountNoticeKind.AccountDeactivated, l, securityUrl: ForgotUrl),
            ["AccountDeletionScheduled"] = l => Notice(AccountNoticeKind.AccountDeletionScheduled, l,
                date: new DateTime(2027, 1, 14, 23, 30, 0, DateTimeKind.Utc), securityUrl: ForgotUrl),
            ["AccountDeleted"] = l => Notice(AccountNoticeKind.AccountDeleted, l),
            ["AccountActionConfirm-delete"] = l => Notice(AccountNoticeKind.AccountActionConfirm, l, actionUrl: LinkUrl,
                validFor: TimeSpan.FromMinutes(60), detail: "delete"),
            ["AccountActionConfirm-deactivate"] = l => Notice(AccountNoticeKind.AccountActionConfirm, l, actionUrl: LinkUrl,
                validFor: TimeSpan.FromMinutes(60), detail: "deactivate"),
            ["NewSignIn"] = l => Notice(AccountNoticeKind.NewSignIn, l, actionUrl: SessionsUrl, userId: UserId, date: Moment,
                securityUrl: ForgotUrl, browser: "Chrome", os: "Windows"),
            ["NewSignIn-summer-time"] = l => Notice(AccountNoticeKind.NewSignIn, l, actionUrl: SessionsUrl, userId: UserId,
                date: new DateTime(2026, 7, 15, 16, 5, 0, DateTimeKind.Utc), securityUrl: ForgotUrl, browser: "Firefox", os: "Linux"),
            ["NewSignIn-unknown-browser"] = l => Notice(AccountNoticeKind.NewSignIn, l, actionUrl: SessionsUrl,
                userId: UserId, date: Moment, securityUrl: ForgotUrl),
            ["SignInCode"] = l => Notice(AccountNoticeKind.SignInCode, l, userId: UserId, expiresAt: Clock.UtcDateTime.AddMinutes(10)),
            // A code for an address with no account: the same message without an account id (registration wording).
            ["SignInCode-registration"] = l => Notice(AccountNoticeKind.SignInCode, l, expiresAt: Clock.UtcDateTime.AddMinutes(10)),
            ["ReauthCode"] = l => Notice(AccountNoticeKind.ReauthCode, l, userId: UserId, expiresAt: Clock.UtcDateTime.AddMinutes(10)),
            // D1: the links come from Identity at send time (the fake issuer answers a fixed one); the deadline is the message's.
            ["TwoFactorDisableLink"] = l => Notice(AccountNoticeKind.TwoFactorDisableLink, l),
            ["TwoFactorDisableStarted"] = l => Notice(AccountNoticeKind.TwoFactorDisableStarted, l, date: new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc),
                securityUrl: ForgotUrl),
            ["TwoFactorDisableStarted-with-browser"] = l => Notice(AccountNoticeKind.TwoFactorDisableStarted, l,
                date: new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc), securityUrl: ForgotUrl, browser: "Chrome", os: "Windows"),
            ["TwoFactorDisableReminderHalf"] = l => Notice(AccountNoticeKind.TwoFactorDisableReminderHalf, l,
                date: new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc), securityUrl: ForgotUrl),
            ["TwoFactorDisableReminderFinal"] = l => Notice(AccountNoticeKind.TwoFactorDisableReminderFinal, l,
                date: new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc), securityUrl: ForgotUrl),
            ["TwoFactorDisableExecuted"] = l => Notice(AccountNoticeKind.TwoFactorDisableExecuted, l, securityUrl: ForgotUrl),
            // With a known user the mail carries its own "To nie ja" link from Identity; the cancel mail always does.
            ["TwoFactorDisableExecuted-with-link"] = l => Notice(AccountNoticeKind.TwoFactorDisableExecuted, l, userId: UserId, securityUrl: ForgotUrl),
            ["TwoFactorDisableCancelled"] = l => Notice(AccountNoticeKind.TwoFactorDisableCancelled, l, userId: UserId, securityUrl: ForgotUrl),
            // Mockup d4: the Google account was connected; its "To nie ja" link comes from Identity at send time.
            ["GoogleLinked"] = l => Notice(AccountNoticeKind.GoogleLinked, l, date: Moment, detail: "anna@gmail.com", securityUrl: ForgotUrl,
                browser: "Chrome", os: "Windows"),
            ["GoogleLinked-unknown-browser"] = l => Notice(AccountNoticeKind.GoogleLinked, l, date: Moment, detail: "anna@gmail.com",
                securityUrl: ForgotUrl),
            // Both links are ordinary pages, never a token.
            ["AccountExists"] = l => Notice(AccountNoticeKind.AccountExists, l, actionUrl: "https://fr-tech.pl/login",
                securityUrl: ForgotUrl),
        };

    public static TheoryData<string, string> Matrix()
    {
        var data = new TheoryData<string, string>();
        foreach (var name in Cases.Keys)
        {
            data.Add(name, "pl");
            data.Add(name, "en");
        }

        return data;
    }

    [Fact]
    public void Every_kind_of_notice_has_a_case()
    {
        var covered = Cases.Values.Select(make => make("pl").Kind).ToHashSet();
        // RegistrationTemplateTests covers the separate registration link renderer and the private reply.
        covered.Add(AccountNoticeKind.SignUpLink);
        Assert.Equal(Enum.GetValues<AccountNoticeKind>().OrderBy(k => k), covered.OrderBy(k => k));
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task The_notice_is_the_one_recorded_in_the_golden_file(string name, string language)
    {
        var notice = Cases[name](language);
        var actual = await RenderAsync(notice);

        var path = Path.Combine(TestDirectory(), "Golden", "AccountNotice", $"{name}.{language}.golden");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual, new System.Text.UTF8Encoding(false));
        }

        Assert.True(File.Exists(path), $"Golden file missing: {path}");
        Assert.Equal(Normalize(File.ReadAllText(path)), Normalize(actual));
    }

    /// <summary>The folder of this source file (the golden files are read and written in the repository, not in bin).</summary>
    private static string TestDirectory([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

    private static string Normalize(string text) => text.Replace("\r\n", "\n");

    internal static async Task<string> RenderAsync(AccountNoticeEmail notice)
    {
        var sender = new CapturingSender();
        var directory = new FakeRecipientDirectory(new Recipient(notice.Email, notice.Language, true));
        var handler = new AccountNoticeEmailMailboxHandler(
            new HandlebarsEmailTemplateRenderer(Options.Create(new EmailBrandingConfiguration { AppUrl = "https://fr-tech.pl" }),
                new FakeTimeProvider(Clock)),
            new EmailComposer(Options.Create(new MailboxConfiguration { SenderName = "FR-TECH", SenderAddress = "no-reply@fr-tech.pl" })),
            sender,
            directory,
            new FakeSignInCodeIssuer(language: notice.Language)
            {
                Email = notice.Email,
                DisableLink = new IssuedDisableLink(new Uri("https://fr-tech.pl/not-me#token=" + new string('A', 43)), notice.Email,
                    notice.Language, Clock.UtcDateTime.AddDays(7)),
            },
            new FakeTimeProvider(Clock),
            NullLogger<AccountNoticeEmailMailboxHandler>.Instance);

        await handler.HandleAsync(notice, default);

        var message = sender.Sent.Single();
        // Only the sign-in alert has a Message-ID of its own; the others get a random one from the host.
        var messageId = message.MessageId is { } id && (id.StartsWith("new-sign-in.", StringComparison.Ordinal)) ? id : "(generated)";
        return $"Subject: {message.Subject}\nTo: {message.To}\nMessage-Id: {messageId}\n"
            + $"===== HTML =====\n{message.HtmlBody}\n===== TEXT =====\n{(message.TextBody ?? "").TrimEnd()}\n";
    }
}
