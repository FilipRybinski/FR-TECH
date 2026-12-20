using System.Security.Cryptography;
using System.Text;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

/// <summary>What a counter counts. Each kind has its own counters, so a lockout of one does not block the others.</summary>
public enum SignInCounter
{
    Password,
    EmailCode,
    TwoFactor,
    Settings,
}

/// <summary>
/// Limit of failed sign-ins (D-S3): after <see cref="SignInThrottlingConfiguration.MaxFailedAttempts"/> failures within the
/// window the counter is locked for the lockout, even with the right credential. A counter is per kind
/// (<see cref="SignInCounter"/>) and per place: a browser stored in <c>KnownBrowsers</c> of the account has its own, every
/// other browser shares the one of the address. A missing, forged or unknown <c>browser_id</c> falls to the address counter
/// and never creates a counter of its own.
/// </summary>
public sealed class SignInThrottle(
    ISignInAttemptRepository attempts,
    TimeProvider timeProvider,
    IOptions<SignInThrottlingConfiguration> options,
    KnownBrowserScope scope)
{
    public sealed record Attempt(string Key, long Number, DateTime? LockedUntil);

    /// <exception cref="TooManySignInAttemptsException">The counter is locked.</exception>
    public async Task EnsureAllowedAsync(SignInCounter kind, string email, CancellationToken cancellationToken)
    {
        var key = await KeyAsync(kind, email, cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (await attempts.GetLockedUntilAsync(key, now, cancellationToken) is { } lockedUntil)
        {
            throw new TooManySignInAttemptsException(lockedUntil - now);
        }
    }

    /// <exception cref="TooManySignInAttemptsException">The counter is already locked.</exception>
    public async Task<Attempt> ReserveAsync(SignInCounter kind, string email, CancellationToken cancellationToken)
    {
        var key = await KeyAsync(kind, email, cancellationToken);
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

    /// <summary>Failures left before the lockout, counting the reserved <paramref name="attempt"/> (the dialogs say "Zostały 4 próby").</summary>
    public int AttemptsLeft(Attempt attempt) => (int)Math.Max(0, options.Value.MaxFailedAttempts - attempt.Number);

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

    /// <summary>
    /// The counter of a kind for this browser. A valid cookie takes one lookup regardless of whether the address exists.
    /// </summary>
    internal async Task<string> KeyAsync(SignInCounter kind, string email, CancellationToken cancellationToken)
    {
        var normalized = _Identity.NormalizeEmail(email);
        if (await scope.FindAsync(normalized, cancellationToken) is { } browser)
        {
            return $"{Prefix(kind)}b|{browser.UserId:N}|{browser.Hash}";
        }

        return KeyFor(kind, normalized);
    }

    /// <summary>The counter of an address for a browser that is not known to the account.</summary>
    internal static string KeyFor(SignInCounter kind, string normalized)
    {
        // Keep existing address lockouts for password sign-in across the change. Every new key has no '@',
        // so an unvalidated password sign-in identifier cannot address someone else's scoped counter.
        if (kind == SignInCounter.Password && normalized.Contains('@'))
        {
            return normalized;
        }

        var addressHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        return $"{Prefix(kind)}a|{addressHash}";
    }

    private static string Prefix(SignInCounter kind) => kind switch
    {
        SignInCounter.Password => "pw|",
        SignInCounter.EmailCode => "ec|",
        SignInCounter.TwoFactor => "tf|",
        SignInCounter.Settings => "st|",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
