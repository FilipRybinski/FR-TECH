namespace Identity.Application.Messages;

/// <summary>
/// Identity's own queue message: "mail a sign-in code to this address" (docs/ARCHITECTURE.md § 3.2 D-U11). It carries the
/// address as typed (normalized), never an account id or a code: the request is queued for every address alike, so the work
/// done before the answer does not tell a known address from an unknown one. The code is made later, by Mailer, at the
/// moment it is mailed (<see cref="Services.IssueSignInCodeHandler"/>), so it is never in a queue, an outbox or a backup.
/// </summary>
/// <param name="Id">Id of the request: a retry replaces its own code, and the e-mail carries it.</param>
/// <param name="Email">The normalized address the code was asked for.</param>
/// <param name="ExpiresAt">
/// End of the code's validity (UTC). The queue retries for longer than a code lives, so a request handled after this
/// moment is dropped instead of mailing a dead code.
/// </param>
/// <param name="Admitted">
/// The request passed the per-network and the service budget of the registration pool (plan § 3). Only an admitted request may
/// start a registration for an address without an account; it changes nothing for an existing account. False for a message
/// queued before the budgets existed.
/// </param>
/// <param name="Language">The language chosen for a registration e-mail (<c>pl</c> or <c>en</c>); null = the default.</param>
/// <param name="Reauth">
/// The code confirms a signed-in person for a sensitive action ("Potwierdź, że to Ty") instead of signing in: the e-mail
/// says so. Only an existing, confirmed account is mailed, and never a registration.
/// </param>
public sealed record SendSignInCode(Guid Id, string Email, DateTime ExpiresAt, bool Admitted = false, string? Language = null,
    bool Reauth = false);
