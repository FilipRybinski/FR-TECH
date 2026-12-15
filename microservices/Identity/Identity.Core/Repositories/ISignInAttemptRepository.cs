namespace Identity.Core.Repositories;

public sealed record SignInReservation(long Number, DateTime? LockedUntil);

public interface ISignInAttemptRepository
{
    /// <summary>End of the lockout of the address, or null when it is not locked (or the lockout is over).</summary>
    Task<DateTime?> GetLockedUntilAsync(string key, DateTime now, CancellationToken cancellationToken);

    /// <summary>
    /// Reserves one verification attempt before checking a credential. A zero number means that an existing lockout
    /// refused the reservation. A positive number with a deadline means this attempt started the lockout.
    /// </summary>
    Task<SignInReservation> ReserveAsync(string key, DateTime now, TimeSpan window, int maxFailures, TimeSpan lockout,
        CancellationToken cancellationToken);

    /// <summary>Returns a successful reservation and optionally clears the earlier attempts in its series.</summary>
    Task ReleaseAsync(string key, long number, DateTime now, TimeSpan window, bool clearEarlier, CancellationToken cancellationToken);

    /// <summary>Deletes counts that are neither locked nor inside a window; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, DateTime now, CancellationToken cancellationToken);
}
