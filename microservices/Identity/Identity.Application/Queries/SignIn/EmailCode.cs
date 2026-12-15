using Identity.Application.Messages;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignIn;

/// <summary>
/// "Zaloguj kodem z e-maila", step 1 (docs/ARCHITECTURE.md § 3.2 D-U11): asks for a six-digit code. The answer is the
/// same whether or not the address has an account, is confirmed or blocked, and whether a code is mailed or the cooldown
/// holds it back.
/// </summary>
public sealed record RequestEmailCode(string Email) : ICommand;

public sealed class RequestEmailCodeHandler(
    IAccountRepository accounts,
    SignInThrottle throttle,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    IOptions<SignInCodeConfiguration> options) : ICommandHandler<RequestEmailCode>
{
    public async Task HandleAsync(RequestEmailCode command, CancellationToken cancellationToken)
    {
        var email = _Identity.NormalizeEmail(command.Email);

        // A locked address (too many failures) is refused for every address alike, existing or not.
        await throttle.EnsureAllowedAsync(SignInThrottle.KeyFor(email), cancellationToken);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        // Includes an account the user deleted themselves; one deleted by an administrator is not found.
        var user = await accounts.GetForSignInAsync(email, cancellationToken);
        if (user is null || !user.IsEmailConfirmed || user.IsBlockedAt(now))
        {
            return;
        }

        // Queued, not sent here: the cooldown and the hourly limit are decided in the background, with the same answer.
        await publisher.PublishAsync(
            new SendSignInCode(Guid.CreateVersion7(), user.Id, now + options.Value.CodeLifetime), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// "Zaloguj kodem z e-maila", step 2: the address and the code. A right code goes on like a right password
/// (<see cref="SignInFlow"/>: two-step verification when it is on, "Aktywuj konto" for a deactivated account, else a
/// session). Wrong codes count toward the sign-in limit of the address, so new codes do not give new guesses.
/// </summary>
public sealed record SignInWithEmailCode(string Email, string Code, bool RememberMe = false) : IQuery<SignInOutcome>;

public sealed class SignInWithEmailCodeHandler(
    SignInFlow flow,
    SignInThrottle throttle,
    EmailSignInCodes codes,
    IAccountRepository accounts,
    TimeProvider timeProvider) : IQueryHandler<SignInWithEmailCode, SignInOutcome>
{
    public async Task<SignInOutcome> HandleAsync(SignInWithEmailCode query, CancellationToken cancellationToken)
    {
        var email = _Identity.NormalizeEmail(query.Email);
        var throttleKey = SignInThrottle.KeyFor(email);

        // Before the code check: during a lockout even the right code is refused.
        await throttle.EnsureAllowedAsync(throttleKey, cancellationToken);

        var user = await accounts.GetForSignInAsync(email, cancellationToken);
        var code = EmailSignInCodes.Normalize(query.Code);
        // The same work for an unknown address, an account without a code and a malformed code.
        var accepted = await codes.TryUseAsync(user?.Id ?? Guid.Empty, code ?? new string('0', EmailSignInCodes.Length), cancellationToken)
                       && code is not null && user is { IsEmailConfirmed: true };
        if (!accepted)
        {
            await throttle.RegisterFailureAsync(throttleKey, cancellationToken);
            throw new InvalidSignInCodeException();
        }

        // Like a password sign-in, the failures are forgotten only when nothing else is missing: with two-step verification
        // on, its own handler forgets them after the last step, so interleaved logins cannot keep resetting the count.
        if (!user!.IsTwoFactorEnabled)
        {
            await throttle.ResetAsync(throttleKey, cancellationToken);
        }

        // Checked after the code, so only the owner of the mailbox learns the account is blocked.
        if (user.IsBlockedAt(timeProvider.GetUtcNow().UtcDateTime))
        {
            throw new AccountBlockedException(user.BlockedUntil, user.ShowBlockReason ? user.BlockReason : null);
        }

        return await flow.ContinueAsync(user, query.RememberMe, SessionMethod.EmailCode, skipTwoFactor: false, cancellationToken);
    }
}
