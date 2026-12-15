namespace Identity.Application.Messages;

/// <summary>Which account e-mail to send.</summary>
public enum AccountEmailKind
{
    Confirmation = 1,
    PasswordReset = 2,

    /// <summary>"Ustaw hasło" of an account created with Google: a reset link with its own text (D-U1).</summary>
    SetPassword = 3,

    /// <summary>Link that confirms the pending new address, sent to that address (D-U3).</summary>
    EmailChange = 4,

    /// <summary>Links that confirm deactivating or deleting an account without a password (D-U8).</summary>
    AccountDeactivation = 5,
    AccountDeletion = 6,

    /// <summary>Proof of the mailbox before creating an account or replacing an unconfirmed one.</summary>
    SignUp = 7,
}

/// <summary>
/// Identity's own queue message (not a contract for other services): "send this account e-mail". Published with the
/// data change that needs it (a new account, a reset request) and handled in the background, where issuing the token
/// in ActionTokens and handing the e-mail to Mailer are retried until they succeed. The request that published it
/// never waits for either service.
/// </summary>
/// <param name="Id">Id of the operation; the token is issued with it (retries skip the cooldown) and the e-mail carries it.</param>
/// <param name="Email">
/// Set (with <see cref="Guid.Empty"/> as <paramref name="UserId"/>) by the forms that take an address from a stranger
/// ("forgot password", "sign-up"): the account is looked up in the background, so the request does the
/// same work, and answers in the same time, for an address that has an account and one that has not.
/// </param>
public sealed record SendAccountEmail(Guid Id, Guid UserId, AccountEmailKind Kind, string? Email = null,
    string? Language = null, DateTime? RequestedAt = null);
