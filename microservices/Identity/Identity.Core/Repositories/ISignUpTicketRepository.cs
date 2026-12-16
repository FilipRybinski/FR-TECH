using Identity.Core.Entities;

namespace Identity.Core.Repositories;

public enum SignUpTicketIssue
{
    /// <summary>The ticket was stored; it replaced the earlier generation, if any.</summary>
    Issued,

    /// <summary>The same request was already stored: a retry, nothing changed.</summary>
    Repeated,

    /// <summary>A different request for the address came inside the cooldown: the earlier ticket stays.</summary>
    TooSoon,
}

public sealed record SignUpLinkClaim(string Email, string Language, Guid RequestId);

/// <summary>What the repository returns for one guess of a code: enough to check it, never the code.</summary>
public sealed record SignUpCodeSecret(byte[] CodeHash, string KeyProtected);

/// <summary>The address and language of the generation that got its secret.</summary>
/// <summary>The secret of the current code ticket of an address, with its generation (the HMAC is bound to it).</summary>
public sealed record SignUpAddressCodeSecret(Guid RequestId, byte[] CodeHash, string KeyProtected);

public sealed record SignUpIssued(string Email, string Language);

public interface ISignUpTicketRepository
{
    /// <summary>
    /// Stores the generation of the address, the worker's step. It has no code or link yet: Mailer asks for it later
    /// (<see cref="TryIssueCodeAsync"/>, <see cref="TryIssueLinkAsync"/>). <paramref name="lifetime"/> is how long Mailer may still ask.
    /// </summary>
    Task<SignUpTicketIssue> TryIssueAsync(string email, Guid requestId, SignUpMethod method, string language,
        DateTime now, TimeSpan lifetime, TimeSpan cooldown, CancellationToken cancellationToken);

    /// <summary>
    /// Mailer's request for the code: stores the HMAC and its protected key on the current, unused, unexpired code ticket
    /// of this generation and returns its address and language; null otherwise. A repeat replaces the earlier code and keeps
    /// the count of guesses.
    /// </summary>
    Task<SignUpIssued?> TryIssueCodeAsync(Guid requestId, byte[] codeHash, string keyProtected, DateTime now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Mailer's request for the link: stores the hash of a new secret on the current, unused link ticket that is not older than
    /// <paramref name="maxAge"/> and sets its end to <paramref name="now"/> + <paramref name="linkLifetime"/>. A repeat replaces the
    /// earlier secret, so only the last link works. Null when the generation is not usable.
    /// </summary>
    Task<SignUpIssued?> TryIssueLinkAsync(Guid requestId, byte[] secretHash, DateTime now, TimeSpan maxAge, TimeSpan linkLifetime,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reserves one guess of the code of this generation before it is compared. Returns the stored hash, or null when the
    /// generation is not the current one, is used, expired, is not a code ticket, has no code yet or has no guesses left.
    /// </summary>
    Task<SignUpCodeSecret?> TryReserveCodeAttemptAsync(string email, Guid requestId, DateTime now, int maxAttempts,
        CancellationToken cancellationToken);

    /// <summary>
    /// Marks the ticket used (once); false when it is not the current, unused, unexpired generation with its secret issued.
    /// For a code, the reserved guesses may equal <paramref name="maxAttempts"/> (the last guess can be the right one).
    /// </summary>
    /// <summary>
    /// The same conditional UPDATE as <see cref="TryReserveCodeAttemptAsync"/>, for a person who typed only the address and the
    /// code: the generation is not known to them, so the statement finds the current one. Counts one guess; null when there is
    /// no usable code ticket for the address.
    /// </summary>
    Task<SignUpAddressCodeSecret?> TryReserveCodeAttemptForAddressAsync(string email, DateTime now, int maxAttempts,
        CancellationToken cancellationToken);

    Task<bool> TryConsumeAsync(string email, Guid requestId, SignUpMethod method, int maxAttempts, DateTime now,
        CancellationToken cancellationToken);

    /// <summary>Uses a link ticket by the hash of its secret, once.</summary>
    Task<SignUpLinkClaim?> TryConsumeLinkAsync(byte[] secretHash, DateTime now, CancellationToken cancellationToken);

    Task<SignUpTicket?> GetAsync(string email, CancellationToken cancellationToken);

    /// <summary>Deletes tickets that expired before <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken);
}
