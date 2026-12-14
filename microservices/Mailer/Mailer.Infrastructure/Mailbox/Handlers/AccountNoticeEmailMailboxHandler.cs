using Mailer.Contracts;
using Mailer.Core.Abstractions;
using Mailer.Infrastructure.Mailbox.Recipients;
using Mailer.Infrastructure.Mailbox.Rendering;
using Mailer.Infrastructure.Mailbox.Sending;
using Microsoft.Extensions.Logging;

namespace Mailer.Infrastructure.Mailbox.Handlers;

/// <summary>
/// Short notices about the account in the generic <c>base</c> template: changes made by an administrator (D4) and the
/// security e-mails of the account settings (docs/ARCHITECTURE.md § 3.2 D-U10). The texts are here (not in templates of
/// their own) because the design has none for them yet; they follow the tone of the others.
/// </summary>
internal sealed class AccountNoticeEmailMailboxHandler(
    IEmailTemplateRenderer renderer,
    IEmailComposer composer,
    IEmailSender sender,
    IRecipientDirectory recipients,
    ILogger<AccountNoticeEmailMailboxHandler> logger) : IMailboxHandler<AccountNoticeEmail>
{
    public async Task HandleAsync(AccountNoticeEmail message, CancellationToken cancellationToken)
    {
        if (message.Kind == AccountNoticeKind.NewSignIn)
        {
            // The alert goes only to the address the account has now (an address changed while the message waited, or a
            // deleted account, gets nothing): the owner's current name and language are used as well.
            if (await CurrentOwnerAsync(message, cancellationToken) is not { } current)
            {
                return;
            }

            message = message with { Name = current.Name, Language = current.Language };
        }

        var language = EmailLanguages.Parse(message.Language);
        var en = language == EmailLanguage.En;
        var notice = Content(message, en, language);

        var paragraphs = notice.Paragraphs.ToList();
        if (notice.Security && notice.Warning is null && message.SecurityUrl is { Length: > 0 })
        {
            paragraphs.Add(en
                ? "If it was not you, reset your password now: " + message.SecurityUrl
                : "Jeśli to nie Ty, od razu zresetuj hasło: " + message.SecurityUrl);
        }

        // Every part is encoded: the reason is written by a person.
        var bodyHtml = string.Concat(paragraphs.Select(p => $"<p style=\"margin:16px 0 0\">{Encode(p)}</p>"));
        string? warningHtml = null;
        string? warningText = null;
        if (notice.Warning is { } warning)
        {
            var resetUrl = message.SecurityUrl is { Length: > 0 } url ? url : null;
            warningHtml = $"<p style=\"margin:16px 0 0\"><strong>{Encode(warning.Text)}</strong>"
                + (resetUrl is null ? "" : $" <a href=\"{Encode(resetUrl)}\" class=\"brand\" style=\"color:#2563EB\">{Encode(warning.LinkLabel)}</a>")
                + "</p>";
            warningText = resetUrl is null ? warning.Text : $"{warning.Text} {warning.LinkLabel}: {resetUrl}";
        }

        var email = renderer.Render(EmailTemplate.Base, language, $"{notice.Title} – FR-TECH", new Dictionary<string, object?>
        {
            ["preheader"] = notice.Preheader ?? paragraphs[0],
            ["label"] = en ? "Your account" : "Twoje konto",
            ["title"] = notice.Title,
            ["greeting"] = message.Kind == AccountNoticeKind.NewSignIn && string.IsNullOrWhiteSpace(message.Name)
                ? en ? "Hi," : "Cześć,"
                : en ? $"Hi {message.Name}," : $"Cześć {message.Name},",
            ["body_html"] = bodyHtml,
            ["body_text"] = string.Join("\n\n", paragraphs),
            ["cta_url"] = notice.CtaLabel is null ? null : message.ActionUrl,
            ["cta_label"] = notice.CtaLabel,
            ["note"] = notice.Note,
            ["warning_html"] = warningHtml,
            ["warning_text"] = warningText,
            ["wide_cta"] = message.Kind == AccountNoticeKind.NewSignIn,
            ["footer_reason"] = notice.Footer ?? (notice.ByAdministrator
                ? en
                    ? "You are receiving this e-mail because an administrator changed your FR-TECH account."
                    : "Otrzymujesz tę wiadomość, bo administrator zmienił Twoje konto FR-TECH."
                : en
                    ? "You are receiving this e-mail because of a change to your FR-TECH account."
                    : "Otrzymujesz tę wiadomość, bo dotyczy zmiany Twojego konta FR-TECH."),
        });

        var mime = composer.Compose(message.Email, message.Name, email);
        // A sign-in alert has a Message-ID of its own, stable per session: a redelivery after the provider accepted the
        // message carries the same one, so the receiving side can recognise the copy (docs/ARCHITECTURE.md § 3.2 D-U10).
        if (message.Kind == AccountNoticeKind.NewSignIn && mime.From.Mailboxes.FirstOrDefault()?.Domain is { Length: > 0 } domain)
        {
            mime.MessageId = $"new-sign-in.{message.Id:N}@{domain}";
        }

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
    private sealed record Notice(string Title, string[] Paragraphs, string? Note, string? CtaLabel = null,
        bool Security = false, bool ByAdministrator = false, Warning? Warning = null, string? Preheader = null,
        string? Footer = null);

    private sealed record Warning(string Text, string LinkLabel);

    private static Notice Content(AccountNoticeEmail message, bool en, EmailLanguage language)
    {
        var validFor = message.ValidFor is { } duration ? language.FormatDuration(duration) : null;
        var linkNote = validFor is null
            ? null
            : en ? $"The link works for {validFor} and only once. If you did not ask for it, ignore this e-mail."
                 : $"Link działa przez {validFor} i tylko raz. Jeśli to nie Ty, zignoruj tę wiadomość.";
        var mistakeNote = en ? "If you think this is a mistake, reply to this e-mail." : "Jeśli uważasz, że to pomyłka, odpowiedz na tę wiadomość.";

        switch (message.Kind)
        {
            case AccountNoticeKind.Blocked:
            {
                var until = message.BlockedUntil is { } end ? language.FormatDate(end) : null;
                var first = en
                    ? until is null ? "Your account has been blocked indefinitely." : $"Your account has been blocked until {until}."
                    : until is null ? "Twoje konto zostało zablokowane bezterminowo." : $"Twoje konto zostało zablokowane do {until}.";
                var second = en ? "You cannot sign in until then." : "Do tego czasu nie możesz się zalogować.";
                string[] paragraphs = message.Reason is { Length: > 0 } reason
                    ? [first, en ? $"Reason: {reason}" : $"Powód: {reason}", second]
                    : [first, second];
                return new(en ? "Account blocked" : "Konto zablokowane", paragraphs, mistakeNote, ByAdministrator: true);
            }
            case AccountNoticeKind.Unblocked:
                return new(en ? "Account unblocked" : "Konto odblokowane",
                [
                    en ? "Your account has been unblocked." : "Twoje konto zostało odblokowane.",
                    en ? "You can sign in again." : "Możesz znowu się zalogować.",
                ], mistakeNote, ByAdministrator: true);
            case AccountNoticeKind.RoleChanged:
            {
                var role = RoleName(message.Role, en);
                return new(en ? "Your role has changed" : "Zmiana roli",
                [
                    en ? $"Your role is now: {role}." : $"Twoja rola to teraz: {role}.",
                    en ? "The change is already active." : "Zmiana już obowiązuje.",
                ], mistakeNote, ByAdministrator: true);
            }
            case AccountNoticeKind.PasswordSetLink:
                return new(en ? "Set a password" : "Ustaw hasło",
                [
                    en ? "You sign in to FR-TECH with Google. Set a password to sign in with your e-mail address too."
                       : "Logujesz się do FR-TECH przez Google. Ustaw hasło, aby logować się też adresem e-mail.",
                ], linkNote, en ? "Set a password" : "Ustaw hasło");
            case AccountNoticeKind.PasswordChanged:
                return new(en ? "Password changed" : "Hasło zostało zmienione",
                [
                    en ? "The password of your account has been changed. Other devices have been signed out."
                       : "Hasło do Twojego konta zostało zmienione. Pozostałe urządzenia zostały wylogowane.",
                ], null, Security: true);
            case AccountNoticeKind.EmailChangeConfirm:
                return new(en ? "Confirm your new e-mail address" : "Potwierdź nowy adres e-mail",
                [
                    en ? "Confirm that you want to use this address for your FR-TECH account."
                       : "Potwierdź, że chcesz używać tego adresu w koncie FR-TECH.",
                    en ? "Until you confirm, the account keeps the old address."
                       : "Do potwierdzenia konto używa dotychczasowego adresu.",
                ], linkNote, en ? "Confirm address" : "Potwierdź adres");
            case AccountNoticeKind.EmailChangeRequested:
                return new(en ? "E-mail change requested" : "Prośba o zmianę adresu e-mail",
                [
                    en ? $"Someone asked to change the e-mail address of your account to {message.Detail}."
                       : $"Poproszono o zmianę adresu e-mail Twojego konta na {message.Detail}.",
                    en ? "The address changes only after it is confirmed from the new mailbox."
                       : "Adres zmieni się dopiero po potwierdzeniu z nowej skrzynki.",
                ], null, Security: true);
            case AccountNoticeKind.EmailChanged:
                return new(en ? "E-mail address changed" : "Adres e-mail zmieniony",
                [
                    en ? $"Your account now uses {message.Detail}. Messages will no longer come to this address."
                       : $"Twoje konto używa teraz adresu {message.Detail}. Na ten adres nie będą już przychodzić wiadomości.",
                    en ? "All devices have been signed out." : "Wszystkie urządzenia zostały wylogowane.",
                ], null, Security: true);
            case AccountNoticeKind.TwoFactorEnabled:
                return new(en ? "Two-step verification on" : "Weryfikacja dwuetapowa włączona",
                [
                    en ? "Signing in with a password now also asks for a code from your authenticator app."
                       : "Logowanie hasłem wymaga teraz także kodu z aplikacji uwierzytelniającej.",
                    en ? "Keep your recovery codes in a safe place." : "Przechowuj kody zapasowe w bezpiecznym miejscu.",
                ], null, Security: true);
            case AccountNoticeKind.TwoFactorDisabled:
                return new(en ? "Two-step verification off" : "Weryfikacja dwuetapowa wyłączona",
                [
                    en ? "Signing in no longer asks for a code from your authenticator app."
                       : "Logowanie nie wymaga już kodu z aplikacji uwierzytelniającej.",
                ], null, Security: true);
            case AccountNoticeKind.AccountDeactivated:
                return new(en ? "Account deactivated" : "Konto dezaktywowane",
                [
                    en ? "Your account has been deactivated and all devices signed out."
                       : "Twoje konto zostało dezaktywowane, a wszystkie urządzenia wylogowane.",
                    en ? "To use it again, just sign in and choose “Activate account”."
                       : "Aby znowu z niego korzystać, po prostu zaloguj się i wybierz „Aktywuj konto”.",
                ], null, Security: true);
            case AccountNoticeKind.AccountDeletionScheduled:
            {
                var date = message.Date is { } at ? language.FormatDate(at) : "";
                return new(en ? "Account will be deleted" : "Konto zostanie usunięte",
                [
                    en ? $"Your account will be deleted for good on {date}, together with its data."
                       : $"Twoje konto zostanie trwale usunięte {date}, razem z jego danymi.",
                    en ? "Changed your mind? Sign in before that date and choose “Restore account”."
                       : "Zmiana zdania? Zaloguj się przed tą datą i wybierz „Przywróć konto”.",
                ], null, Security: true);
            }
            case AccountNoticeKind.AccountDeleted:
                return new(en ? "Account deleted" : "Konto usunięte",
                [
                    en ? "Your FR-TECH account and its data have been deleted for good."
                       : "Twoje konto FR-TECH i jego dane zostały trwale usunięte.",
                    en ? "Thank you for using FR-TECH." : "Dziękujemy za korzystanie z FR-TECH.",
                ], null);
            case AccountNoticeKind.AccountActionConfirm:
            {
                var delete = message.Detail == "delete";
                return new(
                    delete ? en ? "Confirm deleting your account" : "Potwierdź usunięcie konta"
                           : en ? "Confirm deactivating your account" : "Potwierdź dezaktywację konta",
                [
                    delete
                        ? en ? "Confirm that you want to delete your FR-TECH account. You will have 30 days to change your mind."
                             : "Potwierdź, że chcesz usunąć konto FR-TECH. Przez 30 dni możesz zmienić zdanie."
                        : en ? "Confirm that you want to deactivate your FR-TECH account. Signing in brings it back."
                             : "Potwierdź, że chcesz dezaktywować konto FR-TECH. Zalogowanie je przywróci.",
                ], linkNote,
                    delete ? en ? "Delete account" : "Usuń konto" : en ? "Deactivate account" : "Dezaktywuj konto");
            }
            case AccountNoticeKind.NewSignIn:
            {
                // Without these the alert would be a button-less or date-less mail: fail loudly (retry, then the error queue).
                if (message.ActionUrl is not { Length: > 0 } || message.Date is not { } signedInAt)
                {
                    throw new InvalidOperationException($"New sign-in alert {message.Id} lacks its sessions link or its date.");
                }

                var when = language.FormatDateWithZone(signedInAt);
                // The browser and the system only together, as the user sees them in the list of sessions.
                var detail = message.Browser is { Length: > 0 } browser && message.Os is { Length: > 0 } os
                    ? en ? $"Browser: {browser}, system: {os}." : $"Przeglądarka: {browser}, system: {os}."
                    : null;
                var intro = en ? $"There was a sign-in to your account from a new browser: {when}." : $"Zalogowano się na Twoje konto z nowej przeglądarki: {when}.";
                string[] paragraphs = detail is null ? [intro] : [intro, detail];
                return new(en ? "New sign-in to your account" : "Nowe logowanie na Twoje konto", paragraphs,
                    en ? "If this was you, you don't need to do anything." : "Jeśli to Ty, nic nie musisz robić.",
                    en ? "Review active sessions" : "Sprawdź aktywne sesje",
                    Security: true,
                    Warning: new Warning(
                        en ? "If this wasn't you, reset your password and end any sessions you don't recognise."
                           : "Jeśli to nie Ty, zresetuj hasło i zakończ nieznane sesje.",
                        en ? "Reset password" : "Zresetuj hasło"),
                    Preheader: en ? "There was a sign-in to your account from a new browser. Check it was you."
                                  : "Zalogowano się z nowej przeglądarki. Sprawdź, czy to Ty.",
                    Footer: en ? "This email is about your account security, so we send it regardless of your notification settings."
                               : "Ten e-mail dotyczy bezpieczeństwa konta, dlatego wysyłamy go niezależnie od ustawień powiadomień.");
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(message), message.Kind, "Unknown account notice");
        }
    }

    /// <summary>Escapes markup only (like the templates do), so Polish letters stay readable in the source.</summary>
    private static string Encode(string text)
    {
        using var writer = new StringWriter();
        new MinimalHtmlEncoder().Encode(text, writer);
        return writer.ToString();
    }

    private static string RoleName(string? role, bool en) => role switch
    {
        "Administrator" => "Administrator",
        _ => en ? "User" : "Użytkownik",
    };
}
