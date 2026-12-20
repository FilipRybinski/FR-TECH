using Shared.Core.Abstractions;

namespace Mailer.Contracts;

/// <summary>
/// What happened to the account: 1–3 done by an administrator (decision D4, HANDOFF 2026-12-06), the rest by the user
/// in the account settings (docs/ARCHITECTURE.md § 3.2 D-U10).
/// </summary>
public enum AccountNoticeKind
{
    Blocked = 1,
    Unblocked = 2,
    RoleChanged = 3,

    /// <summary>Link that sets the first password of an account created with Google (<see cref="AccountNoticeEmail.ActionUrl"/>).</summary>
    PasswordSetLink = 10,
    PasswordChanged = 11,

    /// <summary>To the new address: link that confirms it (<see cref="AccountNoticeEmail.ActionUrl"/>).</summary>
    EmailChangeConfirm = 12,

    /// <summary>To the old address: someone asked to move the account to <see cref="AccountNoticeEmail.Detail"/>.</summary>
    EmailChangeRequested = 13,

    /// <summary>To the old address: the account now uses <see cref="AccountNoticeEmail.Detail"/>.</summary>
    EmailChanged = 14,
    TwoFactorEnabled = 15,
    TwoFactorDisabled = 16,
    AccountDeactivated = 17,

    /// <summary>The account will be removed on <see cref="AccountNoticeEmail.Date"/> unless the user signs in.</summary>
    AccountDeletionScheduled = 18,
    AccountDeleted = 19,

    /// <summary>
    /// Link that confirms a deactivation (<see cref="AccountNoticeEmail.Detail"/> <c>deactivate</c>) or deletion
    /// (<c>delete</c>) of an account without a password.
    /// </summary>
    AccountActionConfirm = 20,

    /// <summary>
    /// A session started from a browser the account does not know yet (docs/ARCHITECTURE.md § 3.2 D-U10 "nowe logowanie").
    /// <see cref="AccountNoticeEmail.Id"/> is the stable alert identifier for the session, <see cref="AccountNoticeEmail.Date"/> its start,
    /// <see cref="AccountNoticeEmail.ActionUrl"/> the page that lists the sessions (it does not sign anyone in or out).
    /// </summary>
    NewSignIn = 21,

    /// <summary>
    /// The six-digit code of "Zaloguj kodem z e-maila". The message carries no code: <see cref="AccountNoticeEmail.Id"/> is the id
    /// of the request, <see cref="AccountNoticeEmail.UserId"/> the account and <see cref="AccountNoticeEmail.ExpiresAt"/> the end of
    /// the validity; Mailer asks Identity for the code right before it sends (internal gRPC <c>IssueSignInCode</c>), so the code is
    /// never in a queue, an outbox, a dead-letter queue or a backup. A request that expired, or whose account changed, sends nothing.
    /// </summary>
    SignInCode = 22,

    /// <summary>A registration request for an existing address. Both links are ordinary pages and carry no token.</summary>
    AccountExists = 23,

    /// <summary>A registration ticket waiting for delivery. Mailer asks Identity for the URL; <c>ActionUrl</c> stays empty.</summary>
    SignUpLink = 24,

    /// <summary>New recovery codes were created and the old ones stopped working (KON-05). The message never carries the codes.</summary>
    RecoveryCodesRenewed = 25,

    /// <summary>
    /// D1: the one-time mailbox proof for a request to switch two-step verification off. Mailer asks Identity for the link when it
    /// sends (<see cref="AccountNoticeEmail.Id"/> identifies it); <c>ActionUrl</c> stays empty in the queue.
    /// </summary>
    TwoFactorDisableLink = 26,

    /// <summary>D1 (start): the request was accepted; <see cref="AccountNoticeEmail.Date"/> is when two-step verification will be off. Carries "To nie ja" (link asked from Identity at send time).</summary>
    TwoFactorDisableStarted = 27,

    /// <summary>D1: reminder at half of the delay, with "To nie ja".</summary>
    TwoFactorDisableReminderHalf = 28,

    /// <summary>D1: reminder 24 hours before the end, with "To nie ja".</summary>
    TwoFactorDisableReminderFinal = 29,

    /// <summary>D2: two-step verification was switched off after the delay. No link; sessions, trusted browsers and backup codes are gone.</summary>
    TwoFactorDisableExecuted = 30,

    /// <summary>The request to switch two-step verification off was cancelled (from the page after the request). Carries "To nie ja".</summary>
    TwoFactorDisableCancelled = 31,

    /// <summary>
    /// A Google account was connected to the account after the owner signed in (mockup d4). <see cref="AccountNoticeEmail.Detail"/> is the
    /// Google address, <see cref="AccountNoticeEmail.Date"/> the time, <see cref="AccountNoticeEmail.Browser"/> and
    /// <see cref="AccountNoticeEmail.Os"/> the browser. Carries "To nie ja" (link asked from Identity at send time, like the switch-off ones).
    /// </summary>
    GoogleLinked = 40,

    /// <summary>
    /// A code that confirms a signed-in person for a sensitive action (mockup group C, "Potwierdź, że to Ty"). Carried like
    /// <see cref="SignInCode"/> (request id, <see cref="AccountNoticeEmail.UserId"/>, <see cref="AccountNoticeEmail.ExpiresAt"/>;
    /// Mailer asks Identity for the code right before it sends), but the text does not talk about signing in.
    /// </summary>
    ReauthCode = 50,
}

/// <summary>Tells the user about a change of their account (template <c>base</c>).</summary>
/// <param name="Id">Id of the message, for idempotency and logs.</param>
/// <param name="BlockedUntil">For <see cref="AccountNoticeKind.Blocked"/>: end of the block (UTC), null = indefinitely.</param>
/// <param name="Reason">For <see cref="AccountNoticeKind.Blocked"/>: the reason, only when the administrator chose to show it.</param>
/// <param name="Role">For <see cref="AccountNoticeKind.RoleChanged"/>: the new role (<c>User</c> or <c>Administrator</c>).</param>
/// <param name="Language">Language of the e-mail: <c>pl</c> or <c>en</c>.</param>
/// <param name="ActionUrl">The button of link e-mails (it carries the action token).</param>
/// <param name="ValidFor">How long <paramref name="ActionUrl"/> works.</param>
/// <param name="Date">Date of <see cref="AccountNoticeKind.AccountDeletionScheduled"/> (UTC).</param>
/// <param name="Detail">The other address of an e-mail change, or the action of <see cref="AccountNoticeKind.AccountActionConfirm"/>.</param>
/// <param name="SecurityUrl">"Not you? Reset your password" link of security notices (the forgot-password page).</param>
/// <param name="Browser">For <see cref="AccountNoticeKind.NewSignIn"/>: the browser's name ("Chrome"); null when unknown.</param>
/// <param name="Os">For <see cref="AccountNoticeKind.NewSignIn"/>: the system's name ("Windows"); null when unknown.</param>
/// <param name="ExpiresAt">For <see cref="AccountNoticeKind.SignInCode"/>: end of the code's validity (UTC); an expired request is dropped, the mail shows the time left.</param>
/// <param name="UserId">
/// For <see cref="AccountNoticeKind.NewSignIn"/> and <see cref="AccountNoticeKind.SignInCode"/>: the account. The Mailer reads the current verified address from Identity
/// right before sending and sends nothing when the account is gone, unverified or has another address now.
/// </param>
public sealed record AccountNoticeEmail(
    Guid Id,
    string Email,
    AccountNoticeKind Kind,
    DateTime? BlockedUntil = null,
    string? Reason = null,
    string? Role = null,
    string Language = "pl",
    string? ActionUrl = null,
    TimeSpan? ValidFor = null,
    DateTime? Date = null,
    string? Detail = null,
    string? SecurityUrl = null,
    string? Browser = null,
    string? Os = null,
    Guid? UserId = null,
    DateTime? ExpiresAt = null) : ICommand;
