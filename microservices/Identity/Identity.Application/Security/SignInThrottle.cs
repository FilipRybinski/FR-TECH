using Identity.Core.Configuration;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

/// <summary>
/// Limit of failed sign-ins per e-mail address (D-S3): after <see cref="SignInThrottlingConfiguration.MaxFailedAttempts"/>
/// failures within the window, sign-in for the address is refused for the lockout, even with the right password.
/// </summary>
public sealed class SignInThrottle(
    ISignInAttemptRepository attempts,
    TimeProvider timeProvider,
    IOptions<SignInThrottlingConfiguration> options)
{
    public sealed record Attempt(string Key, long Number, DateTime? LockedUntil);

    /// <exception cref="TooManySignInAttemptsException">The address is locked.</exception>
    public async Task EnsureAllowedAsync(string key, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (await attempts.GetLockedUntilAsync(key, now, cancellationToken) is { } lockedUntil)
        {
            throw new TooManySignInAttemptsException(lockedUntil - now);
        }
    }

    /// <exception cref="TooManySignInAttemptsException">The address is already locked.</exception>
    public async Task<Attempt> ReserveAsync(string key, CancellationToken cancellationToken)
    {
        var configuration = options.Value;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var reservation = await attempts.ReserveAsync(key, now, configuration.FailureWindow,
            configuration.MaxFailedAttempts, configuration.LockoutDuration, cancellationToken);
        var attempt = new Attempt(key, reservation.Number, reservation.LockedUntil);
        if (attempt.Number == 0)
        {
            ThrowIfLocked(attempt);
        }

        return attempt;
    }

    /// <summary>The reserved attempt already counts. When it started the lockout, the failure returns 429.</summary>
    public void ThrowIfLocked(Attempt attempt)
    {
        if (attempt.LockedUntil is { } deadline)
        {
            var remaining = deadline - timeProvider.GetUtcNow().UtcDateTime;
            throw new TooManySignInAttemptsException(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        }
    }

    public Task ReleaseAsync(Attempt attempt, bool clearEarlier, CancellationToken cancellationToken) =>
        attempts.ReleaseAsync(attempt.Key, attempt.Number, timeProvider.GetUtcNow().UtcDateTime,
            options.Value.FailureWindow, clearEarlier, cancellationToken);

    /// <summary>The counter of an address: sign-in, the second step and the password checks of the settings share it.</summary>
    public static string KeyFor(string email)
    {
        var normalized = Core.Entities._Identity.NormalizeEmail(email);
        return normalized.Length > Core.Entities.SignInAttempt.KeyMaxLength
            ? normalized[..Core.Entities.SignInAttempt.KeyMaxLength]
            : normalized;
    }
}
