using Shared.Core.Abstractions;

namespace Mailer.Contracts;

/// <summary>
/// Asks Mailer to send the "your collection ends soon" reminder to its owner (template collection-end-reminder).
/// Published on RabbitMQ by PhotoDrop. It carries no address: Mailer asks Identity for the owner's current verified address,
/// name and language right before sending, so an address changed while the message waited is never used.
/// </summary>
/// <param name="Id">Id of the reminder (stable across redeliveries): idempotency key and the Message-ID of the e-mail.</param>
/// <param name="OwnerUserId">Identity user id of the collection's owner, the recipient.</param>
/// <param name="CollectionName">Name of the collection (shown in the text and the subject).</param>
/// <param name="ClosesAtUtc">End of the collection (UTC); Mailer shows it in Polish time with an explicit CET/CEST.</param>
/// <param name="PanelUrl">Absolute HTTPS link to the owner's panel of the collection (needs a sign-in; never a guest link).</param>
public sealed record CollectionEndReminderEmail(
    Guid Id,
    Guid OwnerUserId,
    string CollectionName,
    DateTime ClosesAtUtc,
    string PanelUrl) : ICommand;
