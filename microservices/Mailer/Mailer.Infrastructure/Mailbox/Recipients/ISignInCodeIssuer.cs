namespace Mailer.Infrastructure.Mailbox.Recipients;

/// <summary>The code of a sign-in e-mail, the language of the account it is for, and when the code stops working (set by Identity).</summary>
internal sealed record IssuedSignInCode(string Code, string Email, string Language, DateTime ExpiresAt);

internal sealed class IssuedRegistrationLink(Uri url, string email, string language)
{
    public Uri Url { get; } = url;
    public string Email { get; } = email;
    public string Language { get; } = language;
}

/// <summary>
/// Asks Identity for the sign-in code at the moment the e-mail is sent, so the code is never in a queue or an outbox.
/// </summary>
internal interface ISignInCodeIssuer
{
    /// <summary>
    /// Null (send nothing) when Identity holds no live request with this id (unknown, expired or used up), the account is
    /// gone, unconfirmed, blocked or has another address than the request, or Identity's cooldown or a send limit holds the
    /// request back. The address and the deadline are Identity's own, read from the stored request. A temporary failure of
    /// Identity throws, so the message is retried. Once Identity issued a code, a retry cannot fetch it again.
    /// </summary>
    Task<IssuedSignInCode?> IssueAsync(Guid? userId, Guid requestId, CancellationToken cancellationToken);

    /// <summary>Issues a registration link only for the current eligible request. Nothing from the message is used as the URL.</summary>
    Task<IssuedRegistrationLink?> IssueSignUpLinkAsync(Guid requestId, CancellationToken cancellationToken);
}
