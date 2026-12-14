using Mailer.Contracts;
using Mailer.Core.Abstractions;
using Mailer.Infrastructure.Mailbox.Rendering;
using Mailer.Infrastructure.Mailbox.Sending;

namespace Mailer.Infrastructure.Mailbox.Handlers;

internal sealed class CollectionEndReminderEmailMailboxHandler(
    IEmailTemplateRenderer renderer,
    IEmailComposer composer,
    IEmailSender sender) : IMailboxHandler<CollectionEndReminderEmail>
{
    public Task HandleAsync(CollectionEndReminderEmail message, CancellationToken cancellationToken)
    {
        var language = EmailLanguages.Parse(message.Language);

        // The subject is one line: a name with a line break must not add headers.
        var collectionName = SingleLine(message.CollectionName);
        var subject = language == EmailLanguage.En
            ? $"Your collection “{collectionName}” ends in 24 hours – FR-TECH"
            : $"Zbiórka »{collectionName}« kończy się za 24 h – FR-TECH";

        var email = renderer.Render(EmailTemplate.CollectionEndReminder, language, subject, new Dictionary<string, object?>
        {
            ["name"] = message.Name,
            ["collection_name"] = collectionName,
            ["closes_at"] = language.FormatDateWithZone(message.ClosesAtUtc),
            ["panel_url"] = message.PanelUrl,
        });

        return sender.SendAsync(composer.Compose(message.Email, message.Name, email), cancellationToken);
    }

    private static string SingleLine(string value) =>
        string.Join(' ', value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
