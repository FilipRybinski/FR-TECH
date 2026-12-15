using Identity.Core.Configuration;
using Identity.Core.Entities;

namespace Identity.Core.Repositories;

/// <summary>Every write is one SQL statement, so parallel requests and guesses on several instances stay correct.</summary>
public interface IEmailSignInCodeRepository
{
    /// <summary>
    /// Stores a new code for the account, replacing the previous one. False (nothing stored) when the previous code is
    /// younger than the cooldown or the account reached its send limit, unless the previous code came from the same
    /// <paramref name="requestId"/> (a retry) and is still unused.
    /// </summary>
    Task<bool> TryIssueAsync(Guid userId, Guid requestId, byte[] codeHash, string keyProtected, DateTime now, DateTime expiresAt,
        SignInCodeConfiguration limits, CancellationToken cancellationToken);

    /// <summary>
    /// Counts one guess against the usable code of the account and returns what is needed to check it; null when the
    /// account has no usable code (none, used, expired or out of attempts). The counting and the check of those
    /// conditions are one statement.
    /// </summary>
    Task<EmailSignInCodeSecret?> RegisterAttemptAsync(Guid userId, DateTime now, int maxAttempts, CancellationToken cancellationToken);

    /// <summary>Uses the code up; true for exactly one caller when several present the same right code at once.</summary>
    Task<bool> ConsumeAsync(Guid userId, Guid requestId, DateTime now, CancellationToken cancellationToken);

    /// <summary>Forgets the code of the account (the address changed).</summary>
    Task DeleteForUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Deletes codes that expired before <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken);
}
