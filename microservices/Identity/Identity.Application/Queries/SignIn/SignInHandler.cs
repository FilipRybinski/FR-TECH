using Identity.Application.Security;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignIn;

/// <summary>
/// Sign-in with e-mail and password. Failed attempts are limited per address (<see cref="SignInThrottle"/>, D-S3);
/// a success goes on with <see cref="SignInFlow"/>: a session, the second step (2FA) or "Aktywuj konto".
/// </summary>
public sealed class SignInHandler(
    SignInFlow flow,
    SignInThrottle throttle,
    IPasswordManager passwordManager,
    IAccountRepository accounts,
    IUserIdentityRepository userIdentityRepository,
    TimeProvider timeProvider)
    : IQueryHandler<SignIn, SignInOutcome>
{
    public async Task<SignInOutcome> HandleAsync(SignIn query, CancellationToken cancellationToken)
    {
        var email = _Identity.NormalizeEmail(query.Email);
        var throttleKey = SignInThrottle.KeyFor(email);

        // Before the password check: during a lockout even the right password is refused.
        await throttle.EnsureAllowedAsync(throttleKey, cancellationToken);

        // Includes an account the user deleted themselves: signing in within 30 days restores it (D-U8).
        var user = await accounts.GetForSignInAsync(email, cancellationToken);
        var verification = passwordManager.Verify(query.Password, user?.Password);
        if (user is null || verification is PasswordVerification.Failed)
        {
            // Counted for unknown addresses too, so a lockout does not reveal which accounts exist.
            await throttle.RegisterFailureAsync(throttleKey, cancellationToken);
            throw new InvalidCredentialsException();
        }

        // The password was right: what follows (unconfirmed, blocked) is not a guessing attempt. With two-step verification on
        // the failures stay until the last step is done (its handler forgets them): otherwise someone who knows the password
        // could interleave logins with a few code guesses and never reach the limit.
        if (!user.IsTwoFactorEnabled)
        {
            await throttle.ResetAsync(throttleKey, cancellationToken);
        }

        // Checked after the password, so only the owner of the account learns it is unconfirmed.
        if (!user.IsEmailConfirmed)
        {
            throw new EmailNotConfirmedException();
        }

        // After the password too: a stranger must not learn that an account exists and is blocked.
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (user.IsBlockedAt(now))
        {
            throw new AccountBlockedException(user.BlockedUntil, user.ShowBlockReason ? user.BlockReason : null);
        }

        if (verification is PasswordVerification.SuccessRehashNeeded || !user.HasPassword)
        {
            // Hashes from before the .NET upgrade use fewer PBKDF2 iterations; upgrade them on sign-in. The update also
            // records that the user knows the password (D-U1: accounts linked to Google before the flag existed).
            await userIdentityRepository.UpdatePasswordAsync(
                user.Id, passwordManager.Secure(query.Password), cancellationToken);
        }

        return await flow.ContinueAsync(user, query.RememberMe, SessionMethod.Password, skipTwoFactor: false, cancellationToken);
    }
}
