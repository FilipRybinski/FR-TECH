namespace Identity.Core.Repositories;

/// <summary>Browsers a user has signed in from (docs/ARCHITECTURE.md § 3.2 D-U10). Writing goes with the session (<see cref="IUserSessionRepository.StartAsync"/>).</summary>
public interface IKnownBrowserRepository
{
    /// <summary>Forgets browsers not seen since <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken);
}
