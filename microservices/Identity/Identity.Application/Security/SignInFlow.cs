using Identity.Application.Mapping;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

/// <summary>
/// What follows a correct password or Google sign-in (docs/ARCHITECTURE.md § 3.2 D-U5, D-U8): the second step when
/// two-step verification is on, "Aktywuj konto" for a deactivated or self-deleted account, else a new session.
/// </summary>
public sealed class SignInFlow(
    SessionService sessions,
    ISignInTickets tickets,
    IUserIdentityRepository users,
    TimeProvider timeProvider,
    IOptions<TwoFactorConfiguration> twoFactor,
    IOptions<AdministrationConfiguration> administration)
{
    /// <param name="skipTwoFactor">True only after the second step was finished.</param>
    public async Task<SignInOutcome> ContinueAsync(_Identity user, bool rememberMe, SessionMethod method, bool skipTwoFactor,
        CancellationToken cancellationToken)
    {
        var ticket = new SignInTicket(user.Id, rememberMe, MethodName(method), user.AccessStamp, user.TwoFactorEnabledAt);
        if (!skipTwoFactor && user.IsTwoFactorEnabled)
        {
            return new SignInOutcome(null, new SignInStepDto(SignInStepDto.TwoFactorRequired,
                Challenge: tickets.Issue(SignInTicketPurpose.TwoFactor, ticket, twoFactor.Value.ChallengeLifetime)));
        }

        if (user.IsDeactivated || user.IsDeletedBySelf)
        {
            var reactivation = tickets.Issue(SignInTicketPurpose.Reactivation, ticket, twoFactor.Value.ReactivationLifetime);
            return new SignInOutcome(null, user.IsDeletedBySelf
                ? new SignInStepDto(SignInStepDto.AccountPendingDeletion, Reactivation: reactivation,
                    DeletionAt: user.DeletedAt + administration.Value.DeletedAccountRetention)
                : new SignInStepDto(SignInStepDto.AccountDeactivated, Reactivation: reactivation));
        }

        // The state decided on is the one of the row tested above, whatever happens before the session is saved.
        // A finished second step (skipTwoFactor) is the only thing that trusts the browser (D1).
        return new SignInOutcome(await StartAsync(user, rememberMe, method, DecisionOf(user), secondStepVerified: skipTwoFactor,
            cancellationToken), null);
    }

    /// <summary>Every method, Google included (KON-R01), is decided on the two-step state of the row it was tested on.</summary>
    private static TwoFactorDecision DecisionOf(_Identity user) => TwoFactorDecision.On(user.TwoFactorEnabledAt);

    /// <summary>
    /// Starts the session; the user is signed in. <paramref name="twoFactor"/> is the two-step state the sign-in was decided on,
    /// taken from <paramref name="user"/> (or a ticket), never from the row reloaded below: that one may already have the new state.
    /// </summary>
    public async Task<IdentityDto> StartAsync(_Identity user, bool rememberMe, SessionMethod method, TwoFactorDecision twoFactor,
        bool secondStepVerified, CancellationToken cancellationToken)
    {
        // Read before it is written: an account that never signed in has no "last sign-in", and it stays that way
        // until this sign-in (recorded below, outside of the session transaction) has set it. Only a durable marker
        // counts, so an account whose browsers were forgotten later is not "first" again (D-A2).
        //
        // The row the credential was checked on does not carry the denied modules (loading them there made an existing account
        // visible by one more statement). The session is started from the row read here, by id, with the modules; it must
        // still be the account that was checked: the same access stamp, or nothing is written.
        var current = await users.GetSessionUserAsync(user.Id, cancellationToken);
        if (current is null || current.AccessStamp != user.AccessStamp)
        {
            throw new AccountChangedException();
        }

        var firstSignIn = current.LastSignInAt is null;
        await users.SetLastSignInAsync(current.Id, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        await sessions.StartAsync(current, rememberMe, method, twoFactor, firstSignIn, secondStepVerified, cancellationToken);
        return current.ToDto();
    }

    /// <summary>The ticket's and the API's name of the method; one place, so a new method cannot silently become <c>password</c>.</summary>
    public static string MethodName(SessionMethod method) => method switch
    {
        SessionMethod.Google => "google",
        SessionMethod.EmailCode => "email-code",
        _ => "password",
    };

    public static SessionMethod Method(string value) => value switch
    {
        "google" => SessionMethod.Google,
        "email-code" => SessionMethod.EmailCode,
        _ => SessionMethod.Password,
    };
}

/// <summary>Checks a code of two-step verification: from the app (TOTP) or a recovery code (D-U5).</summary>
public sealed class TwoFactorCodes(ISecretProtector protector, TimeProvider timeProvider)
{
    /// <summary>
    /// True when the code is right; then it is used up on the tracked <paramref name="user"/> (the TOTP step or the
    /// recovery code), which the caller saves. <paramref name="user"/> needs its recovery codes loaded.
    /// </summary>
    public bool TryUse(_Identity user, string? code, string? recoveryCode)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var recovery = string.IsNullOrWhiteSpace(recoveryCode) ? code : recoveryCode;
        if (!string.IsNullOrWhiteSpace(recovery) && RecoveryCodes.IsWellFormed(recovery))
        {
            var hash = RecoveryCodes.Hash(recovery);
            if (user.RecoveryCodes.FirstOrDefault(c => c.UsedAt is null && c.CodeHash == hash) is not { } match)
            {
                return false;
            }

            match.MarkUsed(now);
            return true;
        }

        // The sign-in validator selects the recovery credential when that field is present.
        // A reservation authorizes a single verification, including when both fields are supplied.
        if (!string.IsNullOrWhiteSpace(recoveryCode))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(code) && user.TwoFactorSecret is { } protectedSecret
            && protector.Unprotect(protectedSecret) is { } secret
            && Totp.Verify(secret, code, now, user.TwoFactorLastStep) is { } step)
        {
            user.AcceptTwoFactorStep(step);
            return true;
        }

        return false;
    }
}
