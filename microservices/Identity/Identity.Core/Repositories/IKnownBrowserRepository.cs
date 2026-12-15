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

    /// <summary>Forgets browsers not seen since <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken);
}
