namespace Identity.Core.Repositories;

public interface ISignUpCounterRepository
{
    /// <summary>
    /// Takes one unit of the counter when it is below the limit, in one statement under the row lock: of any number of
    /// parallel callers exactly as many succeed as there are free units. A new UTC day starts the count again.
    /// </summary>
    Task<bool> TryReserveAsync(string key, int limit, DateTime now, CancellationToken cancellationToken);

    /// <summary>
    /// The same reservation as <see cref="TryReserveAsync"/>, but it returns the count of the day including this unit, or 0 when
    /// the limit was reached. The number belongs to the caller's transaction: it is final only after the commit.
    /// </summary>
    Task<int> ReserveAsync(string key, int limit, DateTime now, CancellationToken cancellationToken);

    /// <summary>Takes one address slot only if the previous delivery was at least one cooldown ago, even across midnight.</summary>
    Task<bool> TryReserveCooldownAsync(string key, TimeSpan cooldown, DateTime now, CancellationToken cancellationToken);

    /// <summary>Deletes counters of days before the day of <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken);
}
