using Identity.Application.Security;
using Identity.Core.DTO;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Identity.Application.Services;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignIn;

/// <summary>
/// Second step of any sign-in of an account with two-step verification (password, Google or e-mail code; docs/ARCHITECTURE.md
/// § 3.2 D-U5): the ticket from the first step and a code from the app or a recovery code. Wrong codes count toward the sign-in limit of the address.
/// </summary>
public sealed record SignInTwoFactor(string Challenge, string? Code, string? RecoveryCode) : IQuery<SignInOutcome>;

public sealed class SignInTwoFactorHandler(
    ISignInTickets tickets,
    IAccountRepository accounts,
    TwoFactorCodes codes,
    SignInThrottle throttle,
    SignInFlow flow,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IQueryHandler<SignInTwoFactor, SignInOutcome>
{
    public async Task<SignInOutcome> HandleAsync(SignInTwoFactor query, CancellationToken cancellationToken)
    {
        if (tickets.Read(SignInTicketPurpose.TwoFactor, query.Challenge) is not { } ticket
            || await accounts.GetForUpdateAsync(ticket.UserId, cancellationToken, includeDeletedBySelf: true) is not { } user
            // The account changed since the first step (address, password, block, deletion, role): start again.
            || user.AccessStamp != ticket.AccessStamp)
        {
            throw new TwoFactorChallengeExpiredException();
        }

        var key = SignInThrottle.KeyFor(user.Email);
        await throttle.EnsureAllowedAsync(key, cancellationToken);
        if (!codes.TryUse(user, query.Code, query.RecoveryCode))
        {
            await throttle.RegisterFailureAsync(key, cancellationToken);
            throw new InvalidTwoFactorCodeException();
        }

        await throttle.ResetAsync(key, cancellationToken);
        // The used step or recovery code is saved before the session starts: a code works once.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (user.IsBlockedAt(timeProvider.GetUtcNow().UtcDateTime))
        {
            throw new AccountBlockedException(user.BlockedUntil, user.ShowBlockReason ? user.BlockReason : null);
        }

        return await flow.ContinueAsync(user, ticket.RememberMe, SignInFlow.Method(ticket.Method), skipTwoFactor: true,
            cancellationToken);
    }
}
