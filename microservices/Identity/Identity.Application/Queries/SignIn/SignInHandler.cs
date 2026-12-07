using Identity.Application.Mapping;
using Identity.Application.Security;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignIn;

/// <summary>
/// Sign-in with e-mail and password. Failed attempts are limited per address (<see cref="SignInThrottle"/>, D-S3);
/// a success starts a session with a refresh token (<see cref="SessionService"/>).
/// </summary>
public sealed class SignInHandler(
    SessionService sessionService,
    SignInThrottle throttle,
    IPasswordManager passwordManager,
    IUserIdentityRepository userIdentityRepository,
    TimeProvider timeProvider)
    : IQueryHandler<SignIn, IdentityDto>
{
    public async Task<IdentityDto> HandleAsync(SignIn query, CancellationToken cancellationToken)
    {
        var email = _Identity.NormalizeEmail(query.Email);
        var throttleKey = email.Length > SignInAttempt.KeyMaxLength ? email[..SignInAttempt.KeyMaxLength] : email;

        // Before the password check: during a lockout even the right password is refused.
        await throttle.EnsureAllowedAsync(throttleKey, cancellationToken);

        var user = await userIdentityRepository.GetByEmailAsync(email, cancellationToken);
        var verification = passwordManager.Verify(query.Password, user?.Password);
        if (user is null || verification is PasswordVerification.Failed)
        {
            // Counted for unknown addresses too, so a lockout does not reveal which accounts exist.
            await throttle.RegisterFailureAsync(throttleKey, cancellationToken);
            throw new InvalidCredentialsException();
        }

        // The password was right: what follows (unconfirmed, blocked) is not a guessing attempt.
        await throttle.ResetAsync(throttleKey, cancellationToken);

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

        if (verification is PasswordVerification.SuccessRehashNeeded)
        {
            // Hashes from before the .NET upgrade use fewer PBKDF2 iterations; upgrade them on sign-in.
            await userIdentityRepository.UpdatePasswordAsync(
                user.Id, passwordManager.Secure(query.Password), cancellationToken);
        }

        await userIdentityRepository.SetLastSignInAsync(user.Id, now, cancellationToken);
        await sessionService.StartAsync(user, query.RememberMe, cancellationToken);
        return user.ToDto();
    }
}
