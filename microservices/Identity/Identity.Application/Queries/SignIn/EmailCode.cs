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
    SignInThrottle throttle,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    IEmailSignInCodeRepository codes,
    TimeProvider timeProvider,
    IOptions<SignInCodeConfiguration> options) : ICommandHandler<RequestEmailCode>
{
    public async Task HandleAsync(RequestEmailCode command, CancellationToken cancellationToken)
    {
        var email = _Identity.NormalizeEmail(command.Email);

        // Only the counter of codes counts here: a locked password does not block a request for a code. A locked counter is
        // refused for every address alike, existing or not.
        await throttle.EnsureAllowedAsync(SignInCounter.EmailCode, email, cancellationToken);

        // The queueing work is the same for every address. Delivery eligibility, cooldown and quota are decided in the background.
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var lifetime = options.Value.CodeLifetime <= SignInCodeConfiguration.MaximumCodeLifetime
            ? options.Value.CodeLifetime : SignInCodeConfiguration.MaximumCodeLifetime;
        var request = new EmailSignInCodeRequest(Guid.CreateVersion7(), email, now + lifetime);
        codes.AddRequest(request);
        await publisher.PublishAsync(new SendSignInCode(request.Id, request.Email, request.ExpiresAt), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// "Zaloguj kodem z e-maila", step 2: the address and the code. A right code goes on like a right password
/// (<see cref="SignInFlow"/>: two-step verification when it is on, "Aktywuj konto" for a deactivated account, else a
/// session). Wrong codes count toward the e-mail-code counter, independent of how often a new code is issued.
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

        var attempt = await throttle.ReserveAsync(SignInCounter.EmailCode, email, cancellationToken);

        var user = await accounts.GetForSignInAsync(email, cancellationToken);
        var code = EmailSignInCodes.Normalize(query.Code);
        // The same work for an unknown address, an account without a code and a malformed code.
        var accepted = await codes.TryUseAsync(user?.Id ?? Guid.Empty, user?.AccessStamp ?? Guid.Empty,
                                 code ?? new string('0', EmailSignInCodes.Length), cancellationToken)
                       && code is not null && user is { IsEmailConfirmed: true };
        if (!accepted)
        {
            throttle.ThrowIfLocked(attempt);
            throw new InvalidSignInCodeException();
        }

        // With two-step verification still pending, return just the slot for this correct code.
        await throttle.ReleaseAsync(attempt, clearEarlier: !user!.IsTwoFactorEnabled, cancellationToken);

        // Checked after the code, so only the owner of the mailbox learns the account is blocked.
        if (user.IsBlockedAt(timeProvider.GetUtcNow().UtcDateTime))
        {
            throw new AccountBlockedException(user.BlockedUntil, user.ShowBlockReason ? user.BlockReason : null);
        }

        try
        {
            return await flow.ContinueAsync(user, query.RememberMe, SessionMethod.EmailCode, skipTwoFactor: false, cancellationToken);
        }
        catch (AccountChangedException)
        {
            // The account changed (an address change, a new password) after the code was checked: the code is used up and no
            // session was started. Same answer as for a dead code; the user asks for a new one.
            throw new InvalidSignInCodeException();
        }
    }
}
