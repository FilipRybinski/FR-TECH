using Mailer.Contracts;
using Mailer.Core.Abstractions;
using Mailer.Infrastructure.Mailbox.Recipients;
using Mailer.Infrastructure.Mailbox.Rendering;
using Mailer.Infrastructure.Mailbox.Resources;
using Mailer.Infrastructure.Mailbox.Sending;
using Microsoft.Extensions.Logging;

namespace Mailer.Infrastructure.Mailbox.Handlers;

/// <summary>
/// Short notices about the account in the generic <c>base</c> template: changes made by an administrator (D4) and the
/// security e-mails of the account settings (docs/ARCHITECTURE.md § 3.2 D-U10). Every sentence lives in the resource files
/// <c>Mailbox/Resources/AccountNoticeMessages[.pl].resx</c> and the markup in <c>Templates/[en/]base.*</c>; this handler
/// only picks the kind, puts the data into the sentences and sends. User-written parts (the reason) reach the
/// template as plain values and the template encodes them.
/// </summary>
internal sealed class AccountNoticeEmailMailboxHandler(
    IEmailTemplateRenderer renderer,
    IEmailComposer composer,
    IEmailSender sender,
    IRecipientDirectory recipients,
    ISignInCodeIssuer signInCodes,
    TimeProvider timeProvider,
    ILogger<AccountNoticeEmailMailboxHandler> logger) : IMailboxHandler<AccountNoticeEmail>
{
    public async Task HandleAsync(AccountNoticeEmail message, CancellationToken cancellationToken)
    {
        if (message.Kind == AccountNoticeKind.SignUpLink)
        {
            await SendRegistrationLinkAsync(message, cancellationToken);
            return;
        }

        if (message.Kind == AccountNoticeKind.AccountExists)
        {
            var accountExists = RegistrationEmailTemplates.RenderAccountExists(renderer, EmailLanguages.Parse(message.Language),
                message.ActionUrl, message.SecurityUrl);
            await sender.SendAsync(composer.Compose(message.Email, accountExists), cancellationToken);
            return;
        }

        if (message.Kind == AccountNoticeKind.NewSignIn)
        {
            // The alert goes only to the address the account has now (an address changed while the message waited, or a
            // deleted account, gets nothing): the owner's current language is used as well.
            if (await CurrentOwnerAsync(message, cancellationToken) is not { } current)
            {
                return;
            }

            message = message with { Language = current.Language };
        }

        string? signInCode = null;
        DateTime? codeExpiresAt = null;
        if (message.Kind is AccountNoticeKind.SignInCode or AccountNoticeKind.ReauthCode)
        {
            // The code is fetched now, not carried by the message (never in a queue, an outbox or a dead-letter queue). Identity
            // makes it only for a request it stored, while the request is alive and unused, and the account still has the
            // address of that request and is eligible; it answers "nothing" otherwise, and then nothing is sent. The deadline
            // is Identity's, not the message's: the validity shown is the time left, not the full ten minutes.
            if (message.ExpiresAt is not { } expiresAt)
            {
                throw new InvalidOperationException($"Sign-in code e-mail {message.Id} lacks its expiry.");
            }

            if (expiresAt <= timeProvider.GetUtcNow().UtcDateTime)
            {
                logger.LogInformation("Sign-in code e-mail {EmailId} dropped: the request expired", message.Id);
                return;
            }

            if (await signInCodes.IssueAsync(message.UserId, message.Id, cancellationToken) is not { } issued)
            {
                logger.LogInformation("Sign-in code e-mail {EmailId} dropped: Identity made no code for the request", message.Id);
                return;
            }

            var left = issued.ExpiresAt - timeProvider.GetUtcNow().UtcDateTime;
            if (left <= TimeSpan.Zero || !string.Equals(message.Email, issued.Email, StringComparison.OrdinalIgnoreCase))
            {
                logger.LogInformation("Sign-in code e-mail {EmailId} dropped: expired or address changed", message.Id);
                return;
            }

            signInCode = issued.Code;
            codeExpiresAt = issued.ExpiresAt;
            message = message with { Email = issued.Email, Language = issued.Language, ValidFor = left };
        }

        var carriesDisableLink = IsDisableLink(message);
        if (carriesDisableLink)
        {
            // D1: the one-time link is made now (Identity keeps only its hash), never carried by the queue or the outbox. Identity
            // answers "nothing" once the request is no longer pending, and then nothing is sent.
            var link = await signInCodes.IssueTwoFactorDisableLinkAsync(message.Id, cancellationToken);
            var left = link is null ? TimeSpan.Zero : link.ExpiresAt - timeProvider.GetUtcNow().UtcDateTime;
            if (link is null || !string.Equals(message.Email, link.Email, StringComparison.OrdinalIgnoreCase) || left <= TimeSpan.Zero)
            {
                logger.LogInformation("Two-step switch-off e-mail {EmailId} dropped: Identity made no link for it", message.Id);
                return;
            }

            message = message with { ActionUrl = link.Url.AbsoluteUri, ValidFor = left, Language = link.Language };
        }

        var language = EmailLanguages.Parse(message.Language);
        var notice = Content(message, language, signInCode);

        var paragraphs = notice.Paragraphs.ToList();
        if (notice.Security && !notice.Compact && notice.Warning is null && message.SecurityUrl is { Length: > 0 })
        {
            paragraphs.Add(Text(language, "Common_ResetPasswordHint", message.SecurityUrl));
        }

        var securityUrl = message.SecurityUrl is { Length: > 0 } url ? url : null;
        var facts = notice.Compact ? Facts(message, language, timeProvider.GetUtcNow().UtcDateTime) : null;
        // A compact notice without its own one-time link offers "It was not me" through the password reset page: it changes
        // nothing until the owner confirms there.
        var ctaUrl = notice.CtaLabel is null ? null : message.ActionUrl;
        var ctaLabel = notice.CtaLabel;
        if (notice.Compact && ctaUrl is null && securityUrl is not null)
        {
            ctaUrl = securityUrl;
            ctaLabel = Text(language, "TwoFactorDisableNotMe_Cta");
        }

        var email = renderer.Render(EmailTemplate.Base, language, $"{notice.Title} – FR-TECH", new Dictionary<string, object?>
        {
            ["preheader"] = notice.Preheader ?? paragraphs[0],
            ["label"] = notice.Compact ? null : Text(language, "Common_Label"),
            ["title"] = notice.Title,
            ["greeting"] = notice.Compact ? null : Text(language, "Common_Greeting"),
            ["compact"] = notice.Compact,
            ["facts"] = facts,
            ["paragraphs"] = paragraphs,
            ["closing"] = notice.Closing,
            ["cta_url"] = ctaUrl,
            ["cta_label"] = ctaLabel,
            ["code"] = notice.Code,
            ["note"] = notice.Note,
            ["warning_text"] = notice.Warning?.Text,
            ["warning_url"] = notice.Warning is null ? null : securityUrl,
            ["warning_link_label"] = notice.Warning?.LinkLabel,
            ["wide_cta"] = message.Kind == AccountNoticeKind.NewSignIn,
            ["footer_reason"] = notice.Footer ?? Text(language, notice.ByAdministrator ? "Common_FooterAdministrator" : "Common_FooterAccountChange"),
        });

        var mime = composer.Compose(message.Email, email);
        if (carriesDisableLink)
        {
            // The link carries a secret: the provider must not rewrite it through its own tracking address.
            mime.Headers.Add("X-Mailgun-Track-Clicks", "no");
        }

        // A sign-in alert has a Message-ID of its own, stable per session: a redelivery after the provider accepted the
        // message carries the same one, so the receiving side can recognise the copy (docs/ARCHITECTURE.md § 3.2 D-U10).
        if (message.Kind == AccountNoticeKind.NewSignIn && mime.From.Mailboxes.FirstOrDefault()?.Domain is { Length: > 0 } domain)
        {
            mime.MessageId = $"new-sign-in.{message.Id:N}@{domain}";
        }
        if (codeExpiresAt <= timeProvider.GetUtcNow().UtcDateTime)
        {
            return;
        }

        await sender.SendAsync(mime, cancellationToken);
    }

    /// <summary>
    /// "Hasło zmienione" and "Weryfikacja dwuetapowa wyłączona" carry their own "To nie ja" link when Identity made one for them
    /// (it names the account in <see cref="AccountNoticeEmail.UserId"/>); without it they offer the password reset page.
    /// </summary>
    private static bool IsDisableLink(AccountNoticeEmail message) => message.Kind is AccountNoticeKind.TwoFactorDisableLink
        or AccountNoticeKind.TwoFactorDisableStarted or AccountNoticeKind.TwoFactorDisableReminderHalf
        or AccountNoticeKind.TwoFactorDisableReminderFinal or AccountNoticeKind.GoogleLinked or AccountNoticeKind.TwoFactorDisableCancelled
        || (message.Kind is AccountNoticeKind.PasswordChanged or AccountNoticeKind.TwoFactorDisableExecuted && message.UserId is not null);

    private async Task SendRegistrationLinkAsync(AccountNoticeEmail message, CancellationToken cancellationToken)
    {
        var issued = await signInCodes.IssueSignUpLinkAsync(message.Id, cancellationToken);
        if (issued is null || !string.Equals(message.Email, issued.Email, StringComparison.OrdinalIgnoreCase)) return;

        var rendered = RegistrationEmailTemplates.RenderSignUpLink(renderer, EmailLanguages.Parse(issued.Language), issued.Url);
        var mime = composer.Compose(issued.Email, rendered);
        mime.Headers.Add("X-Mailgun-Track-Clicks", "no");
        await sender.SendAsync(mime, cancellationToken);
    }

    /// <summary>
    /// The account behind a sign-in alert as it is now, or null (the alert is dropped, not an error) when the account is
    /// gone, has no verified address, or its address is no longer the one the alert was queued for. A temporary failure
    /// of Identity throws, so the message is retried.
    /// </summary>
    private async Task<Recipient?> CurrentOwnerAsync(AccountNoticeEmail message, CancellationToken cancellationToken)
    {
        if (message.UserId is not { } userId)
        {
            throw new InvalidOperationException($"New sign-in alert {message.Id} lacks its account.");
        }

        var current = await recipients.FindAsync(userId, cancellationToken);
        if (current is not { EmailConfirmed: true } || string.IsNullOrWhiteSpace(current.Email))
        {
            logger.LogWarning("New sign-in alert {AlertId} dropped: user {UserId} is gone or has no verified e-mail", message.Id, userId);
            return null;
        }

        if (!string.Equals(current.Email, message.Email, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("New sign-in alert {AlertId} dropped: the address of user {UserId} changed", message.Id, userId);
            return null;
        }

        return current;
    }

    /// <param name="Security">Adds "if it was not you, reset your password".</param>
    /// <param name="Warning">Bold "if it was not you" sentence followed by a link to reset the password (new sign-in).</param>
    /// <param name="Preheader">Replaces the first paragraph as the inbox preview, for notices whose first paragraph carries details.</param>
    /// <param name="Footer">Replaces the reason line of the footer.</param>
    /// <param name="Closing">Paragraphs of a compact notice shown after its facts box (mockup d1, d2).</param>
    private sealed record Notice(string Title, string[] Paragraphs, string? Note, string? CtaLabel = null,
        bool Security = false, bool ByAdministrator = false, Warning? Warning = null, string? Preheader = null,
        string? Footer = null, string? Code = null, bool Compact = false, string[]? Closing = null);

    private sealed record Fact(string Label, string Value);

    /// <summary>The "what happened" box of a compact notice: the browser (when known) and the moment of sending.</summary>
    private static List<Fact> Facts(AccountNoticeEmail message, EmailLanguage language, DateTime now)
    {
        var facts = new List<Fact>();
        var browser = string.Join(", ", new[] { message.Browser, message.Os }.Where(part => !string.IsNullOrWhiteSpace(part)));
        if (browser.Length > 0) facts.Add(new Fact(Text(language, "Facts_Browser"), browser));
        facts.Add(new Fact(Text(language, "Facts_When"), language.FormatDateWithZone(now)));
        return facts;
    }

    private sealed record Warning(string Text, string LinkLabel);

    private static string Text(EmailLanguage language, string key, params object?[] args) =>
        AccountNoticeMessages.Get(language, key, args);

    private static Notice Content(AccountNoticeEmail message, EmailLanguage language, string? signInCode)
    {
        string T(string key, params object?[] args) => Text(language, key, args);

        var linkNote = message.ValidFor is { } duration ? T("Common_LinkNote", language.FormatDuration(duration)) : null;
        var mistakeNote = T("Common_MistakeNote");

        switch (message.Kind)
        {
            case AccountNoticeKind.Blocked:
            {
                var first = message.BlockedUntil is { } end
                    ? T("Blocked_UntilParagraph", language.FormatDate(end))
                    : T("Blocked_IndefiniteParagraph");
                var second = T("Blocked_ConsequenceParagraph");
                string[] paragraphs = message.Reason is { Length: > 0 } reason
                    ? [first, T("Blocked_ReasonParagraph", reason), second]
                    : [first, second];
                return new(T("Blocked_Title"), paragraphs, mistakeNote, ByAdministrator: true);
            }
            case AccountNoticeKind.Unblocked:
                return new(T("Unblocked_Title"), [T("Unblocked_P1"), T("Unblocked_P2")], mistakeNote, ByAdministrator: true);
            case AccountNoticeKind.RoleChanged:
                return new(T("RoleChanged_Title"), [T("RoleChanged_P1", RoleName(language, message.Role)), T("RoleChanged_P2")],
                    mistakeNote, ByAdministrator: true);
            case AccountNoticeKind.PasswordSetLink:
                return new(T("PasswordSetLink_Title"), [T("PasswordSetLink_P1")], linkNote, T("PasswordSetLink_Cta"));
            case AccountNoticeKind.PasswordChanged:
                return new(T("PasswordChanged_Title"), [T("PasswordChanged_P1")], null,
                    message.UserId is null ? null : T("TwoFactorDisableNotMe_Cta"), Security: true, Compact: true,
                    Footer: T("Compact_Footer"));
            case AccountNoticeKind.EmailChangeConfirm:
                return new(T("EmailChangeConfirm_Title"), [T("EmailChangeConfirm_P1"), T("EmailChangeConfirm_P2")], linkNote,
                    T("EmailChangeConfirm_Cta"));
            case AccountNoticeKind.EmailChangeRequested:
                return new(T("EmailChangeRequested_Title"), [T("EmailChangeRequested_P1", message.Detail), T("EmailChangeRequested_P2")],
                    null, Security: true);
            case AccountNoticeKind.EmailChanged:
                return new(T("EmailChanged_Title"), [T("EmailChanged_P1", message.Detail), T("EmailChanged_P2")], null, Security: true);
            case AccountNoticeKind.TwoFactorEnabled:
                return new(T("TwoFactorEnabled_Title"), [T("TwoFactorEnabled_P1"), T("TwoFactorEnabled_P2")], null, Security: true);
            case AccountNoticeKind.TwoFactorDisabled:
                return new(T("TwoFactorDisabled_Title"), [T("TwoFactorDisabled_P1")], null, Security: true);
            case AccountNoticeKind.RecoveryCodesRenewed:
                return new(T("RecoveryCodesRenewed_Title"), [T("RecoveryCodesRenewed_P1"), T("RecoveryCodesRenewed_P2")], null, Security: true);
            case AccountNoticeKind.AccountDeactivated:
                return new(T("AccountDeactivated_Title"), [T("AccountDeactivated_P1"), T("AccountDeactivated_P2")], null, Security: true);
            case AccountNoticeKind.AccountDeletionScheduled:
            {
                var date = message.Date is { } at ? language.FormatDate(at) : "";
                return new(T("AccountDeletionScheduled_Title"), [T("AccountDeletionScheduled_P1", date), T("AccountDeletionScheduled_P2")],
                    null, Security: true);
            }
            case AccountNoticeKind.AccountDeleted:
                return new(T("AccountDeleted_Title"), [T("AccountDeleted_P1"), T("AccountDeleted_P2")], null);
            case AccountNoticeKind.AccountActionConfirm:
            {
                var kind = message.Detail == "delete" ? "AccountActionConfirmDelete" : "AccountActionConfirmDeactivate";
                return new(T($"{kind}_Title"), [T($"{kind}_P1")], linkNote, T($"{kind}_Cta"));
            }
            case AccountNoticeKind.NewSignIn:
            {
                // Without these the alert would be a button-less or date-less mail: fail loudly (retry, then the error queue).
                if (message.ActionUrl is not { Length: > 0 } || message.Date is not { } signedInAt)
                {
                    throw new InvalidOperationException($"New sign-in alert {message.Id} lacks its sessions link or its date.");
                }

                var intro = T("NewSignIn_Intro", language.FormatDateWithZone(signedInAt));
                // The browser and the system only together, as the user sees them in the list of sessions.
                string[] paragraphs = message.Browser is { Length: > 0 } browser && message.Os is { Length: > 0 } os
                    ? [intro, T("NewSignIn_Detail", browser, os)]
                    : [intro];
                return new(T("NewSignIn_Title"), paragraphs, T("NewSignIn_Note"), T("NewSignIn_Cta"),
                    Security: true,
                    Warning: new Warning(T("NewSignIn_WarningText"), T("NewSignIn_WarningLink")),
                    Preheader: T("NewSignIn_Preheader"),
                    Footer: T("NewSignIn_Footer"));
            }
            case AccountNoticeKind.TwoFactorDisableLink:
                return new(T("TwoFactorDisableLink_Title"), [T("TwoFactorDisableLink_P1"), T("TwoFactorDisableLink_P2")], linkNote,
                    T("TwoFactorDisableLink_Cta"));
            case AccountNoticeKind.TwoFactorDisableStarted:
            case AccountNoticeKind.TwoFactorDisableReminderHalf:
            case AccountNoticeKind.TwoFactorDisableReminderFinal:
            {
                // Without the deadline the mail would not say when it happens: fail loudly (retry, then the error queue).
                if (message.Date is not { } at)
                {
                    throw new InvalidOperationException($"Two-step switch-off e-mail {message.Id} lacks its deadline.");
                }

                var kind = message.Kind switch
                {
                    AccountNoticeKind.TwoFactorDisableStarted => "TwoFactorDisableStarted",
                    AccountNoticeKind.TwoFactorDisableReminderHalf => "TwoFactorDisableReminderHalf",
                    _ => "TwoFactorDisableReminderFinal",
                };
                if (message.Kind == AccountNoticeKind.TwoFactorDisableStarted)
                {
                    return new(T("TwoFactorDisableStarted_Title"),
                        [T("TwoFactorDisableStarted_P1", language.FormatDateWithZone(at))], null,
                        T("TwoFactorDisableNotMe_Cta"), Compact: true, Footer: T("Compact_Footer"),
                        Closing: [T("TwoFactorDisableStarted_P2")]);
                }

                return new(T($"{kind}_Title"), [T($"{kind}_P1", language.FormatDateWithZone(at)), T("TwoFactorDisableNotMe_P2")],
                    message.ValidFor is { } valid ? T("TwoFactorDisableNotMe_Note", language.FormatDuration(valid)) : null,
                    T("TwoFactorDisableNotMe_Cta"));
            }
            case AccountNoticeKind.GoogleLinked:
            {
                // Without the Google address and the time the mail would say nothing a stranger's connection could be recognised by.
                if (message.Detail is not { Length: > 0 } google || message.Date is not { } linkedAt)
                {
                    throw new InvalidOperationException($"Google connected e-mail {message.Id} lacks its address or its time.");
                }

                var paragraphs = new List<string>
                {
                    T("GoogleLinked_P1"),
                    T("GoogleLinked_Facts", google, language.FormatDateWithZone(linkedAt)),
                };
                if (message.Browser is { Length: > 0 } browser && message.Os is { Length: > 0 } os)
                {
                    paragraphs.Add(T("NewSignIn_Detail", browser, os));
                }

                return new(T("GoogleLinked_Title"), [.. paragraphs], T("GoogleLinked_Note"), T("TwoFactorDisableNotMe_Cta"),
                    Footer: T("NewSignIn_Footer"));
            }
            case AccountNoticeKind.TwoFactorDisableExecuted:
                return new(T("TwoFactorDisableExecuted_Title"), [T("TwoFactorDisableExecuted_P1")],
                    null, message.UserId is null ? null : T("TwoFactorDisableNotMe_Cta"), Security: true, Compact: true,
                    Footer: T("Compact_Footer"), Closing: [T("TwoFactorDisableExecuted_P2")]);
            case AccountNoticeKind.TwoFactorDisableCancelled:
                return new(T("TwoFactorDisableCancelled_Title"), [T("TwoFactorDisableCancelled_P1"), T("TwoFactorDisableCancelled_P2")],
                    null, T("TwoFactorDisableNotMe_Cta"), Security: true, Compact: true, Footer: T("Compact_Footer"));
            case AccountNoticeKind.SignInCode:
            case AccountNoticeKind.ReauthCode:
            {
                // A code mail without its code or validity would be useless: fail loudly (retry, then the error queue).
                if (signInCode is not { Length: > 0 } || message.ValidFor is not { } validFor)
                {
                    throw new InvalidOperationException($"Sign-in code e-mail {message.Id} lacks its code or its validity.");
                }

                var valid = language.FormatDuration(validFor);
                // The code stays out of the inbox preview and out of the subject.
                if (message.UserId is null)
                {
                    return new(T("RegistrationCode_Title"), [T("RegistrationCode_P1")], T("RegistrationCode_Note", valid),
                        Preheader: T("RegistrationCode_Title"), Footer: T("RegistrationCode_Footer"), Code: signInCode);
                }

                if (message.Kind == AccountNoticeKind.ReauthCode)
                {
                    return new(T("ReauthCode_Title"), [T("ReauthCode_P1")], T("ReauthCode_Note", valid),
                        Preheader: T("ReauthCode_Preheader", valid), Footer: T("ReauthCode_Footer"), Code: signInCode);
                }

                return new(T("SignInCode_Title"), [T("SignInCode_P1")], T("SignInCode_Note", valid),
                    Preheader: T("SignInCode_Preheader", valid), Footer: T("SignInCode_Footer"), Code: signInCode);
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(message), message.Kind, "Unknown account notice");
        }
    }

    private static string RoleName(EmailLanguage language, string? role) =>
        Text(language, role == "Administrator" ? "Role_Administrator" : "Role_User");
}
