namespace Identity.Core.Repositories;

public interface ISignInAttemptRepository
{
    /// <summary>End of the lockout of the address, or null when it is not locked (or the lockout is over).</summary>
    Task<DateTime?> GetLockedUntilAsync(string key, DateTime now, CancellationToken cancellationToken);

    /// <summary>
    /// Counts one failure atomically: a count older than <paramref name="window"/> starts again; reaching
    /// <paramref name="maxFailures"/> locks the address until <c>now + lockout</c> and starts a new count.
    /// Returns the end of the lockout when this failure caused one.
    /// </summary>
    Task<DateTime?> RegisterFailureAsync(string key, DateTime now, TimeSpan window, int maxFailures, TimeSpan lockout,
        CancellationToken cancellationToken);

    /// <summary>A successful sign-in forgets the failures.</summary>
    Task ResetAsync(string key, CancellationToken cancellationToken);

    /// <summary>Deletes counts that are neither locked nor inside a window; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, DateTime now, CancellationToken cancellationToken);
}
