using Shared.Core.Abstractions;

namespace Mailer.Contracts;

/// <summary>What an administrator did to the account (decision D4, HANDOFF 2026-12-06).</summary>
public enum AccountNoticeKind
{
    Blocked = 1,
    Unblocked = 2,
    RoleChanged = 3,
}

/// <summary>Tells the user about a change of their account made by an administrator (template <c>base</c>).</summary>
/// <param name="Id">Id of the message, for idempotency and logs.</param>
/// <param name="BlockedUntil">For <see cref="AccountNoticeKind.Blocked"/>: end of the block (UTC), null = indefinitely.</param>
/// <param name="Reason">For <see cref="AccountNoticeKind.Blocked"/>: the reason, only when the administrator chose to show it.</param>
/// <param name="Role">For <see cref="AccountNoticeKind.RoleChanged"/>: the new role (<c>User</c> or <c>Administrator</c>).</param>
/// <param name="Language">Language of the e-mail: <c>pl</c> or <c>en</c>.</param>
public sealed record AccountNoticeEmail(
    Guid Id,
    string Email,
    string Name,
    AccountNoticeKind Kind,
    DateTime? BlockedUntil = null,
    string? Reason = null,
    string? Role = null,
    string Language = "pl") : ICommand;
