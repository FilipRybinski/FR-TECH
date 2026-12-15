using Shared.Core.Abstractions;

namespace Mailer.Contracts;

/// <summary>Retired: kept so Mailer can acknowledge queued copies without sending them.</summary>
/// <param name="Id">Id of the message, for idempotency and logs.</param>
/// <param name="Email">Recipient.</param>
/// <param name="ConfirmUrl">Link that confirms the address; it carries the action token.</param>
/// <param name="ValidFor">How long the link works, shown in the message (e.g. "24 godziny").</param>
/// <param name="Language">Language of the e-mail: <c>pl</c> or <c>en</c> (the recipient's preference); anything else falls back to Polish.</param>
public sealed record ConfirmationEmail(
    Guid Id,
    string Email,
    string ConfirmUrl,
    TimeSpan ValidFor,
    string Language = "pl") : ICommand;
