using Shared.Core.Abstractions;

namespace Mailer.Contracts;

/// <summary>
/// Asks Mailer to send the "your collection ends in 24 hours" reminder to its owner (template collection-end-reminder).
/// Published on RabbitMQ by PhotoDrop.
/// </summary>
/// <param name="Id">Id of the message, for idempotency and logs.</param>
/// <param name="Email">Recipient: the verified address of the collection's owner.</param>
/// <param name="Name">First name used in the greeting.</param>
/// <param name="CollectionName">Name of the collection (shown in the text and the subject).</param>
/// <param name="ClosesAtUtc">End of the collection (UTC); Mailer shows it in Polish time with an explicit CET/CEST.</param>
/// <param name="PanelUrl">Absolute link to the owner's panel of the collection (needs a sign-in; never a guest link).</param>
/// <param name="Language">Language of the e-mail: <c>pl</c> or <c>en</c> (the recipient's preference); anything else falls back to Polish.</param>
public sealed record CollectionEndReminderEmail(
    Guid Id,
    string Email,
    string Name,
    string CollectionName,
    DateTime ClosesAtUtc,
    string PanelUrl,
    string Language = "pl") : ICommand;
