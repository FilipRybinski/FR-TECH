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
    /// <exception cref="TooManySignInAttemptsException">The address is locked.</exception>
    public async Task EnsureAllowedAsync(string key, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (await attempts.GetLockedUntilAsync(key, now, cancellationToken) is { } lockedUntil)
        {
            throw new TooManySignInAttemptsException(lockedUntil - now);
        }
    }

    /// <exception cref="TooManySignInAttemptsException">This failure locked the address.</exception>
    public async Task RegisterFailureAsync(string key, CancellationToken cancellationToken)
    {
        var configuration = options.Value;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (await attempts.RegisterFailureAsync(key, now, configuration.FailureWindow, configuration.MaxFailedAttempts,
                configuration.LockoutDuration, cancellationToken) is { } lockedUntil)
        {
            throw new TooManySignInAttemptsException(lockedUntil - now);
        }
    }

    public Task ResetAsync(string key, CancellationToken cancellationToken) => attempts.ResetAsync(key, cancellationToken);

    /// <summary>The counter of an address: sign-in, the second step and the password checks of the settings share it.</summary>
    public static string KeyFor(string email)
    {
        var normalized = Core.Entities._Identity.NormalizeEmail(email);
        return normalized.Length > Core.Entities.SignInAttempt.KeyMaxLength
            ? normalized[..Core.Entities.SignInAttempt.KeyMaxLength]
            : normalized;
    }
}
