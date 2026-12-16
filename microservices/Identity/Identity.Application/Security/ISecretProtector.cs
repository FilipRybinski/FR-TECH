namespace Identity.Application.Security;

/// <summary>Encrypts values stored in the database (the TOTP secret) and short-lived tickets the browser carries.</summary>
public interface ISecretProtector
{
    string Protect(string value);

    /// <summary>Null when the value was not made by <see cref="Protect"/> or the keys changed.</summary>
    string? Unprotect(string value);
}

/// <summary>What a sign-in ticket lets the browser finish (docs/ARCHITECTURE.md § 3.2 D-U5, D-U8).</summary>
public enum SignInTicketPurpose
{
    /// <summary>The password was right; the second step (code) is missing.</summary>
    TwoFactor,

    /// <summary>The sign-in was right; the account is deactivated or being deleted and waits for "Aktywuj konto".</summary>
    Reactivation,
}

/// <summary>
/// Protects the random HMAC key of a sign-in code in the database. Its own cryptographic purpose, apart from
/// <see cref="ISecretProtector"/> (TOTP secrets), so the two kinds of secret cannot be opened with each other's key ring entry.
/// </summary>
public interface ISignInCodeKeys
{
    string Protect(byte[] key);

    /// <summary>Null when the value was not made by <see cref="Protect"/> or the keys changed.</summary>
    byte[]? Unprotect(string value);
}

/// <param name="Method"><c>password</c>, <c>google</c> or <c>email-code</c>: how the session will be shown.</param>
/// <param name="AccessStamp">
/// The access stamp of the account when the first step was done. The second step is refused when the account changed in
/// between (address, password, block, deletion, role, a device signed out): a ticket cannot outlive such a change.
/// </param>
/// <param name="TwoFactorEnabledAt">
/// The activation time of two-step verification when the first step was done (null = off; also for tickets issued before the
/// field existed). A reactivation is refused when it differs: switching it on does not renew the stamp.
/// </param>
public sealed record SignInTicket(Guid UserId, bool RememberMe, string Method, Guid AccessStamp, DateTime? TwoFactorEnabledAt = null);

/// <summary>Encrypted, time-limited tickets between the steps of a sign-in; nothing is stored on the server.</summary>
public interface ISignInTickets
{
    string Issue(SignInTicketPurpose purpose, SignInTicket ticket, TimeSpan lifetime);

    /// <summary>Null when the ticket is invalid, expired or made for another purpose.</summary>
    SignInTicket? Read(SignInTicketPurpose purpose, string value);
}
