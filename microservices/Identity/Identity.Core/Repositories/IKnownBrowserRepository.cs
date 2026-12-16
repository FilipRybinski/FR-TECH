using Identity.Core.Entities;

namespace Identity.Core.Repositories;

/// <summary>Browsers a user has signed in from (docs/ARCHITECTURE.md § 3.2 D-U10). Writing goes with the session (<see cref="IUserSessionRepository.StartAsync"/>).</summary>
public interface IKnownBrowserRepository
{
    /// <summary>
    /// The id of the account with this (normalized) address that has signed in from the browser, or null. One query
    /// whatever the address: it is the same for an address with an account and one without.
    /// </summary>
    Task<Guid?> FindUserIdAsync(string email, string browserHash, DateTime validSince, CancellationToken cancellationToken);

    /// <summary>Remembers a browser in the caller's transaction; true when it was newly registered.</summary>
    Task<bool> RememberAsync(Guid userId, string browserHash, DateTime now, CancellationToken cancellationToken);

    /// <summary>
    /// D1: trusts the browser after a successful second step, in the caller's transaction. Keeps the original grant while it is still
    /// valid (the absolute 90 days run from it), otherwise starts a new one; always renews the last use.
    /// </summary>
    Task TrustAsync(Guid userId, string browserHash, string? label, DateTime now, CancellationToken cancellationToken);

    /// <summary>True when the account trusts this browser at <paramref name="now"/>.</summary>
    Task<bool> IsTrustedAsync(Guid userId, string browserHash, DateTime now, CancellationToken cancellationToken);

    /// <summary>The browsers the account trusts at <paramref name="now"/>, newest grant first.</summary>
    Task<IReadOnlyList<KnownBrowser>> GetTrustedAsync(Guid userId, DateTime now, CancellationToken cancellationToken);

    /// <summary>Withdraws the trust of every browser of the account (the rows stay: they only mean "known"); returns how many were trusted.</summary>
    Task<int> ClearTrustAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Withdraws the trust of one browser; false when it was not trusted.</summary>
    Task<bool> RemoveTrustAsync(Guid userId, string browserHash, CancellationToken cancellationToken);

    /// <summary>Forgets browsers not seen since <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken);
}
