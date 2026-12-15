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

/// <param name="Method"><c>password</c>, <c>google</c> or <c>email-code</c>: how the session will be shown.</param>
public sealed record SignInTicket(Guid UserId, bool RememberMe, string Method);

/// <summary>Encrypted, time-limited tickets between the steps of a sign-in; nothing is stored on the server.</summary>
public interface ISignInTickets
{
    string Issue(SignInTicketPurpose purpose, SignInTicket ticket, TimeSpan lifetime);

    /// <summary>Null when the ticket is invalid, expired or made for another purpose.</summary>
    SignInTicket? Read(SignInTicketPurpose purpose, string value);
}
