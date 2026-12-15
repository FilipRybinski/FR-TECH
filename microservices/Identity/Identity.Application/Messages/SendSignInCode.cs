namespace Identity.Application.Messages;

/// <summary>
/// Identity's own queue message: "make a sign-in code for this account and mail it" (docs/ARCHITECTURE.md § 3.2 D-U11).
/// The code is made when the message is handled, so it never travels through the queue or the outbox of this service.
/// </summary>
/// <param name="Id">Id of the request: a retry replaces its own code, and the e-mail carries it (a redelivery is the same e-mail).</param>
/// <param name="ExpiresAt">
/// End of the code's validity (UTC). The queue retries for longer than a code lives, so a request handled after this
/// moment is dropped instead of mailing a dead code.
/// </param>
public sealed record SendSignInCode(Guid Id, Guid UserId, DateTime ExpiresAt);
