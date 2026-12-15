namespace Mailer.Infrastructure.Mailbox.Recipients;

/// <summary>The code of a sign-in e-mail and the language of the account it is for.</summary>
internal sealed record IssuedSignInCode(string Code, string Language);

/// <summary>
/// Asks Identity for the sign-in code at the moment the e-mail is sent, so the code is never in a queue or an outbox.
/// </summary>
internal interface ISignInCodeIssuer
{
    /// <summary>
    /// Null (send nothing) when the request expired, the account is gone, unconfirmed, blocked or has another address now,
    /// or Identity's cooldown or a send limit holds the request back. A temporary failure of Identity throws, so the
    /// message is retried (a retry of the same request replaces its own code).
    /// </summary>
    Task<IssuedSignInCode?> IssueAsync(Guid userId, Guid requestId, string email, DateTime expiresAt, CancellationToken cancellationToken);
}
