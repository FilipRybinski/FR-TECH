using Mailer.Contracts;
using Mailer.Core.Abstractions;
using Mailer.Infrastructure.Mailbox.Recipients;
using Mailer.Infrastructure.Mailbox.Rendering;
using Mailer.Infrastructure.Mailbox.Sending;
using Microsoft.Extensions.Logging;

namespace Mailer.Infrastructure.Mailbox.Handlers;

/// <summary>
/// The reminder before the end of a collection. The address, name and language are read from Identity right before sending
/// (an address changed while the message waited is never used); an owner who is gone or has no verified address gets nothing.
/// </summary>
internal sealed class CollectionEndReminderEmailMailboxHandler(
    IEmailTemplateRenderer renderer,
    IEmailComposer composer,
    IEmailSender sender,
    IRecipientDirectory recipients,
    TimeProvider timeProvider,
    ILogger<CollectionEndReminderEmailMailboxHandler> logger) : IMailboxHandler<CollectionEndReminderEmail>
{
    /// <summary>The subject promises "in 24 hours" only while at least this much is left (a late switch-on says "soon").</summary>
    private static readonly TimeSpan PromisedLead = TimeSpan.FromHours(23);

    public async Task HandleAsync(CollectionEndReminderEmail message, CancellationToken cancellationToken)
    {
        var remaining = message.ClosesAtUtc - timeProvider.GetUtcNow().UtcDateTime;
        if (remaining <= TimeSpan.Zero)
        {
            logger.LogWarning("End reminder {ReminderId} dropped: the collection already ended", message.Id);
            return;
        }

        var recipient = await recipients.FindAsync(message.OwnerUserId, cancellationToken);
        if (recipient is not { EmailConfirmed: true } || string.IsNullOrWhiteSpace(recipient.Email))
        {
            logger.LogWarning("End reminder {ReminderId} dropped: user {UserId} is gone or has no verified e-mail", message.Id,
                message.OwnerUserId);
            return;
        }

        var language = EmailLanguages.Parse(recipient.Language);

        // The subject is one line: a name with a line break must not add headers.
        var collectionName = SingleLine(message.CollectionName);
        var inTwentyFourHours = remaining >= PromisedLead;
        var subject = language == EmailLanguage.En
            ? $"Your collection “{collectionName}” ends {(inTwentyFourHours ? "in 24 hours" : "soon")} – FR-TECH"
            : $"Zbiórka »{collectionName}« kończy się {(inTwentyFourHours ? "za 24 h" : "wkrótce")} – FR-TECH";

        var email = renderer.Render(EmailTemplate.CollectionEndReminder, language, subject, new Dictionary<string, object?>
        {
            ["name"] = recipient.Name,
            ["collection_name"] = collectionName,
            ["closes_at"] = language.FormatDateWithZone(message.ClosesAtUtc),
            ["panel_url"] = message.PanelUrl,
        });

        var mime = composer.Compose(recipient.Email, recipient.Name, email);
        // Stable per reminder: a redelivery after the provider accepted the message carries the same Message-ID, so the
        // receiving side can recognise the copy.
        if (mime.From.Mailboxes.FirstOrDefault()?.Domain is { Length: > 0 } domain)
        {
            mime.MessageId = $"end-reminder.{message.Id:N}@{domain}";
        }

        await sender.SendAsync(mime, cancellationToken);
    }

    private static string SingleLine(string value) =>
        string.Join(' ', value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
