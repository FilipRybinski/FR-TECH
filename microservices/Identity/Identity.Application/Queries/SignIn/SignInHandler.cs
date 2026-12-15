using Identity.Application.Security;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignIn;

/// <summary>
/// Sign-in with e-mail and password. The password counter is scoped to the address or known browser
/// (<see cref="SignInThrottle"/>, D-S3);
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

        var attempt = await throttle.ReserveAsync(SignInCounter.Password, email, cancellationToken);

        // Includes an account the user deleted themselves: signing in within 30 days restores it (D-U8).
        var user = await accounts.GetForSignInAsync(email, cancellationToken);
        var verification = passwordManager.Verify(query.Password, user?.Password);
        if (user is null || verification is PasswordVerification.Failed)
        {
            // Counted for unknown addresses too, so a lockout does not reveal which accounts exist.
            throttle.ThrowIfLocked(attempt);
            throw new InvalidCredentialsException();
        }

        // A correct password returns its own slot. Clear earlier password failures only on the single-factor path.
        // The second factor has its own counter, which a correct password never clears.
        await throttle.ReleaseAsync(attempt, clearEarlier: !user.IsTwoFactorEnabled, cancellationToken);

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
