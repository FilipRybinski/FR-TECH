using Identity.Core.Configuration;
using Identity.Core.Entities;

namespace Identity.Core.Repositories;

/// <summary>Every write is one SQL statement, so parallel requests and guesses on several instances stay correct.</summary>
public interface IEmailSignInCodeRepository
{
    /// <summary>Records the request in the same save as the queued work, for any valid address.</summary>
    void AddRequest(EmailSignInCodeRequest request);

    /// <summary>Authorizes delivery to the eligible account once, in the consumer's outbox transaction.</summary>
    Task<bool> TryBindRequestAsync(Guid requestId, string email, Guid userId, Guid accessStamp, DateTime now,
        CancellationToken cancellationToken);

    /// <summary>Reads the live request that the background worker authorized for this account.</summary>
    Task<EmailSignInCodeRequest?> GetPendingRequestAsync(Guid requestId, Guid userId, DateTime now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Stores a new code for the account, replacing the previous one. False (nothing stored) when the account no longer has
    /// <paramref name="accessStamp"/> (checked in the same statement, with the account row locked against a concurrent
    /// change), when the previous code is younger than the cooldown, or when the account reached its hourly or daily send
    /// limit. Only a live, unused request that was authorized for the current account state can issue a code.
    /// </summary>
    Task<bool> TryIssueAsync(Guid userId, Guid accessStamp, Guid requestId, byte[] codeHash, string keyProtected, DateTime now,
        SignInCodeConfiguration limits, CancellationToken cancellationToken);

    /// <summary>
    /// Counts one guess against the usable code of the account and returns what is needed to check it; null when the
    /// account has no usable code (none, used, expired, out of attempts, or made for another access stamp). The counting and the check of those
    /// conditions are one statement.
    /// </summary>
    Task<EmailSignInCodeSecret?> RegisterAttemptAsync(Guid userId, Guid accessStamp, DateTime now, int maxAttempts, CancellationToken cancellationToken);

    /// <summary>
    /// Uses the code up; true for exactly one caller when several present the same right code at once, and only while the
    /// account still has <paramref name="accessStamp"/> (the account row is locked against a concurrent change meanwhile).
    /// </summary>
    Task<bool> ConsumeAsync(Guid userId, Guid accessStamp, Guid requestId, DateTime now, CancellationToken cancellationToken);

    /// <summary>Forgets the code of the account (the address changed).</summary>
    Task DeleteForUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Deletes codes that expired before <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken);

    /// <summary>Deletes request metadata after its deadline.</summary>
    Task<int> DeleteExpiredRequestsAsync(DateTime now, CancellationToken cancellationToken);
}
