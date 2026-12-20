using ActionTokens.Contracts;
using Identity.Application.Account;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Shared.Core.Abstractions;

namespace Identity.Application.Commands.ResetPassword;

/// <summary>
/// A new password from the reset (or "Ustaw hasło", D-U1) link. Every device is signed out at once (D-U4): sessions are
/// revoked and the stamp change makes the session tokens stale in every service. The link is bound to the account stamp it was
/// issued for (plan §4.2): a token without a stamp, or one whose stamp is no longer the account's, is refused, and the account row
/// is locked before anything is read, so a takeover or any other change that renews the stamp cannot interleave. Only a confirmed
/// account can reset: a reset never confirms the address.
/// An account with two-step verification also needs a code from the app or a recovery code (KON-R02). Order: link checked →
/// attempt reserved in the two-step counter <b>outside</b> the transaction (so a failed reset, which rolls back, still counts) →
/// transaction: account locked, code checked on the locked row (a recovery code works once), password set, code and link used
/// → attempt released after success.
/// </summary>
public sealed class ResetPasswordHandler(
    IActionTokensClient actionTokens,
    IAccountRepository accounts,
    AccountActions actions,
    IPasswordManager passwordManager,
    IUnitOfWork unitOfWork,
    KnownBrowserScope browsers,
    TwoFactorCodes codes,
    SignInThrottle throttle,
    ITwoFactorDisableRepository? disableRequests = null) : ICommandHandler<ResetPassword>
{
    public async Task HandleAsync(ResetPassword command, CancellationToken cancellationToken)
    {
        const ActionTokenPurpose purpose = ActionTokenPurpose.PasswordReset;
        var checkedToken = await actionTokens.CheckStampedAsync(purpose, command.Token, cancellationToken)
                           ?? throw new InvalidAccountLinkException();
        if (checkedToken.SubjectStamp is not { } stamp)
        {
            throw new InvalidAccountLinkException();
        }

        var userId = checkedToken.SubjectId;

        // The first send of a two-step account has no code: it only says so and changes nothing, not even a counter.
        // Read without a lock; the locked row below decides.
        var account = await accounts.GetAccountByStampAsync(userId, stamp, cancellationToken) ?? throw new InvalidAccountLinkException();
        var needsCode = account.TwoFactorEnabled;
        if (needsCode && string.IsNullOrWhiteSpace(command.Code))
        {
            throw new TwoFactorStepRequiredException();
        }

        // Reserved before the transaction and kept when it rolls back: wrong codes cannot be guessed without a limit.
        var attempt = needsCode
            ? await throttle.ReserveAsync(SignInCounter.TwoFactor, account.Email, cancellationToken)
            : null;

        // Hash outside the transaction: it is slow on purpose and must not hold the row lock.
        var securedPassword = passwordManager.Secure(command.Password);
        (string Id, DateTime RememberedAt)? browser = null;

        // Lock first, change, consume last, in one transaction: two requests with the same link both pass the check,
        // but the second one's consume fails, rolling its change back.
        try
        {
            await ResetAsync();
        }
        catch (InvalidTwoFactorCodeException) when (attempt is not null)
        {
            // The reservation already counts; when it started the lockout the answer is 429.
            throttle.ThrowIfLocked(attempt);
            throw;
        }

        if (attempt is not null)
        {
            await throttle.ReleaseAsync(attempt, clearEarlier: true, cancellationToken);
        }

        if (browser is { } remembered)
        {
            browsers.SetCookie(remembered.Id, remembered.RememberedAt);
        }

        Task ResetAsync() => unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var user = await accounts.GetForUpdateByStampAsync(userId, stamp, ct) ?? throw new InvalidAccountLinkException();
            if (!user.IsEmailConfirmed)
            {
                throw new InvalidAccountLinkException();
            }

            // On the locked row: two resets with the same recovery code cannot both pass.
            if (user.IsTwoFactorEnabled)
            {
                if (attempt is null)
                {
                    // Two-step verification was switched on after the first read: ask for the code.
                    throw new TwoFactorStepRequiredException();
                }

                if (!codes.TryUse(user, command.Code, null))
                {
                    throw new InvalidTwoFactorCodeException(throttle.AttemptsLeft(attempt));
                }

                // D1 (W2): a reset that verified the second step cancels a waiting request to switch two-step verification off.
                if (disableRequests is not null)
                {
                    await disableRequests.CancelPendingAsync(user.Id, Identity.Core.Entities.TwoFactorDisableRequest.Reasons.SecondStep, actions.Now, ct);
                }
            }

            var now = actions.Now;
            user.SetPassword(securedPassword, now);

            // A new password ends every session: whoever knew the old one is signed out everywhere.
            await actions.NoticeAsync(user, disableRequests, AccountNoticeKind.PasswordChanged, ct);
            await actions.PublishAccessChangedAsync(user, reissueCurrent: false, ct);
            await actions.SaveAndEndSessionsAsync(user, keepCurrent: false, ct);

            // Until the reset verifies a second factor (KON-R02), mailbox proof is enough to remember only a non-2FA account.
            if (!user.IsTwoFactorEnabled)
            {
                browser = (await browsers.RememberAfterResetAsync(userId, now, ct), now);
            }

            var consumed = await actionTokens.ConsumeStampedAsync(purpose, command.Token, ct);
            if (consumed is null || consumed.SubjectId != userId || consumed.SubjectStamp != stamp)
            {
                throw new InvalidAccountLinkException();
            }
        }, cancellationToken);
    }
}
