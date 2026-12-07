using Mailer.Contracts;
using Mailer.Core.Abstractions;
using Mailer.Infrastructure.Mailbox.Rendering;
using Mailer.Infrastructure.Mailbox.Sending;

namespace Mailer.Infrastructure.Mailbox.Handlers;

/// <summary>
/// Short notices about account changes made by an administrator, in the generic <c>base</c> template. The texts are
/// here (not in a template of their own) because the design has none for them yet; they follow the tone of the others.
/// </summary>
internal sealed class AccountNoticeEmailMailboxHandler(
    IEmailTemplateRenderer renderer,
    IEmailComposer composer,
    IEmailSender sender) : IMailboxHandler<AccountNoticeEmail>
{
    public Task HandleAsync(AccountNoticeEmail message, CancellationToken cancellationToken)
    {
        var language = EmailLanguages.Parse(message.Language);
        var english = language == EmailLanguage.En;
        var (title, paragraphs) = Content(message, english, language);

        var email = renderer.Render(EmailTemplate.Base, language, $"{title} – FR-TECH", new Dictionary<string, object?>
        {
            ["preheader"] = paragraphs[0],
            ["label"] = english ? "Your account" : "Twoje konto",
            ["title"] = title,
            ["greeting"] = english ? $"Hi {message.Name}," : $"Cześć {message.Name},",
            // Every part is encoded: the reason is written by a person.
            ["body_html"] = string.Concat(paragraphs.Select(p =>
                $"<p style=\"margin:16px 0 0\">{Encode(p)}</p>")),
            ["body_text"] = string.Join("\n\n", paragraphs),
            ["note"] = english
                ? "If you think this is a mistake, reply to this e-mail."
                : "Jeśli uważasz, że to pomyłka, odpowiedz na tę wiadomość.",
            ["footer_reason"] = english
                ? "You are receiving this e-mail because an administrator changed your FR-TECH account."
                : "Otrzymujesz tę wiadomość, bo administrator zmienił Twoje konto FR-TECH.",
        });

        return sender.SendAsync(composer.Compose(message.Email, message.Name, email), cancellationToken);
    }

    private static (string Title, string[] Paragraphs) Content(AccountNoticeEmail message, bool english, EmailLanguage language)
    {
        switch (message.Kind)
        {
            case AccountNoticeKind.Blocked:
            {
                var until = message.BlockedUntil is { } end ? language.FormatDate(end) : null;
                var first = english
                    ? until is null ? "Your account has been blocked indefinitely." : $"Your account has been blocked until {until}."
                    : until is null ? "Twoje konto zostało zablokowane bezterminowo." : $"Twoje konto zostało zablokowane do {until}.";
                var second = english ? "You cannot sign in until then." : "Do tego czasu nie możesz się zalogować.";
                return message.Reason is { Length: > 0 } reason
                    ? (english ? "Account blocked" : "Konto zablokowane", [first, english ? $"Reason: {reason}" : $"Powód: {reason}", second])
                    : (english ? "Account blocked" : "Konto zablokowane", [first, second]);
            }
            case AccountNoticeKind.Unblocked:
                return (english ? "Account unblocked" : "Konto odblokowane",
                [
                    english ? "Your account has been unblocked." : "Twoje konto zostało odblokowane.",
                    english ? "You can sign in again." : "Możesz znowu się zalogować.",
                ]);
            case AccountNoticeKind.RoleChanged:
            {
                var role = RoleName(message.Role, english);
                return (english ? "Your role has changed" : "Zmiana roli",
                [
                    english ? $"Your role is now: {role}." : $"Twoja rola to teraz: {role}.",
                    english ? "The change is already active." : "Zmiana już obowiązuje.",
                ]);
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

    private static string RoleName(string? role, bool english) => role switch
    {
        "Administrator" => english ? "Administrator" : "Administrator",
        _ => english ? "User" : "Użytkownik",
    };
}
