using Mailer.Contracts;
using Mailer.Core.Abstractions;
using Mailer.Infrastructure.Mailbox.Rendering;
using Mailer.Infrastructure.Mailbox.Sending;

namespace Mailer.Infrastructure.Mailbox.Handlers;

/// <summary>
/// Short notices about the account in the generic <c>base</c> template: changes made by an administrator (D4) and the
/// security e-mails of the account settings (docs/archive/ACCOUNT-SETTINGS.md D-U10). The texts are here (not in templates of
/// their own) because the design has none for them yet; they follow the tone of the others.
/// </summary>
internal sealed class AccountNoticeEmailMailboxHandler(
    IEmailTemplateRenderer renderer,
    IEmailComposer composer,
    IEmailSender sender) : IMailboxHandler<AccountNoticeEmail>
{
    public Task HandleAsync(AccountNoticeEmail message, CancellationToken cancellationToken)
    {
        var language = EmailLanguages.Parse(message.Language);
        var en = language == EmailLanguage.En;
        var notice = Content(message, en, language);

        var paragraphs = notice.Paragraphs.ToList();
        if (notice.Security && message.SecurityUrl is { Length: > 0 })
        {
            paragraphs.Add(en
                ? "If it was not you, reset your password now: " + message.SecurityUrl
                : "Jeśli to nie Ty, od razu zresetuj hasło: " + message.SecurityUrl);
        }

        var email = renderer.Render(EmailTemplate.Base, language, $"{notice.Title} – FR-TECH", new Dictionary<string, object?>
        {
            ["preheader"] = paragraphs[0],
            ["label"] = en ? "Your account" : "Twoje konto",
            ["title"] = notice.Title,
            ["greeting"] = en ? $"Hi {message.Name}," : $"Cześć {message.Name},",
            // Every part is encoded: the reason is written by a person.
            ["body_html"] = string.Concat(paragraphs.Select(p => $"<p style=\"margin:16px 0 0\">{Encode(p)}</p>")),
            ["body_text"] = string.Join("\n\n", paragraphs),
            ["cta_url"] = notice.CtaLabel is null ? null : message.ActionUrl,
            ["cta_label"] = notice.CtaLabel,
            ["note"] = notice.Note,
            ["footer_reason"] = notice.ByAdministrator
                ? en
                    ? "You are receiving this e-mail because an administrator changed your FR-TECH account."
                    : "Otrzymujesz tę wiadomość, bo administrator zmienił Twoje konto FR-TECH."
                : en
                    ? "You are receiving this e-mail because of a change to your FR-TECH account."
                    : "Otrzymujesz tę wiadomość, bo dotyczy zmiany Twojego konta FR-TECH.",
        });

        return sender.SendAsync(composer.Compose(message.Email, message.Name, email), cancellationToken);
    }

    /// <param name="Security">Adds "if it was not you, reset your password".</param>
    private sealed record Notice(string Title, string[] Paragraphs, string? Note, string? CtaLabel = null,
        bool Security = false, bool ByAdministrator = false);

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
