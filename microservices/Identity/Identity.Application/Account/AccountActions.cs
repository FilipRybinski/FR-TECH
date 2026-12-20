using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Options;
using Shared.Core.Access;

namespace Identity.Application.Account;

/// <summary>
/// Steps every account settings action shares (docs/ARCHITECTURE.md § 3.2): loading the account, checking the current
/// password against the sign-in limit, ending sessions, telling other services and the user.
/// </summary>
public sealed class AccountActions(
    IAccountRepository accounts,
    IUserSessionRepository sessions,
    SessionService sessionService,
    SignInThrottle throttle,
    IPasswordManager passwords,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    IOptions<AccountLinksConfiguration> links,
    IRequestClient? client = null)
{
    public DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <exception cref="UserNotFoundException">The account does not exist or is deleted.</exception>
    public async Task<_Identity> LoadAsync(Guid userId, CancellationToken cancellationToken) =>
        await accounts.GetForUpdateAsync(userId, cancellationToken) ?? throw new UserNotFoundException();

    /// <summary>
    /// The current password of a confirming dialog (§ 3a). A wrong one counts toward the settings counter
    /// (5 in 15 min, then <c>TOO_MANY_ATTEMPTS</c>), so the dialogs cannot be used to guess it.
    /// </summary>
    /// <exception cref="PasswordRequiredException">The account has no password (created with Google).</exception>
    /// <exception cref="InvalidPasswordException">The password is wrong.</exception>
    public async Task EnsurePasswordAsync(_Identity user, string? password, CancellationToken cancellationToken)
    {
        if (!user.HasPassword)
        {
            throw new PasswordRequiredException();
        }

        var attempt = await throttle.ReserveAsync(SignInCounter.Settings, user.Email, cancellationToken);
        if (string.IsNullOrEmpty(password) || passwords.Verify(password, user.Password) is PasswordVerification.Failed)
        {
            throttle.ThrowIfLocked(attempt);
            throw new InvalidPasswordException(throttle.AttemptsLeft(attempt));
        }
        await throttle.ReleaseAsync(attempt, clearEarlier: false, cancellationToken);
    }

    /// <summary>A code in settings uses the same limit without clearing earlier attempts on success.</summary>
    public async Task<T> VerifyCodeAsync<T>(_Identity user, Func<T?> verify, CancellationToken cancellationToken) where T : struct
    {
        var attempt = await throttle.ReserveAsync(SignInCounter.Settings, user.Email, cancellationToken);
        if (verify() is not { } result)
        {
            throttle.ThrowIfLocked(attempt);
            throw new InvalidTwoFactorCodeException();
        }
        await throttle.ReleaseAsync(attempt, clearEarlier: false, cancellationToken);
        return result;
    }

    public string Secure(string password) => passwords.Secure(password);

    public Task<Guid?> CurrentSessionAsync(CancellationToken cancellationToken) => sessionService.CurrentSessionIdAsync(cancellationToken);

    /// <summary>
    /// Ends every other session (<paramref name="keepCurrent"/>) or all of them, and forgets the browsers of the account
    /// (this request's browser stays known when its session stays), so later sign-ins from forgotten browsers alert (D-A2).
    /// Only inside <see cref="SaveAndEndSessionsAsync"/> or <see cref="SignOutDevicesAsync"/>: the new account stamp must
    /// be saved before this runs, in the same transaction.
    /// </summary>
    private async Task<int> EndSessionsAsync(_Identity user, bool keepCurrent, CancellationToken cancellationToken)
    {
        var current = keepCurrent ? await CurrentSessionAsync(cancellationToken) : null;
        var browser = keepCurrent ? sessionService.CurrentBrowserHash() : null;
        var ended = await sessions.RevokeAllAsync(user.Id, current, browser, Now, cancellationToken);
        // D1: the browser that stays known (password change keeps the current one) no longer skips anything; trust is gone for all.
        await sessions.ClearTrustAsync(user.Id, cancellationToken);
        return ended;
    }

    /// <summary>Saves the account and withdraws every browser trust (D1) in one transaction.</summary>
    public Task SaveAndClearTrustAsync(Guid userId, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await unitOfWork.SaveChangesAsync(ct);
            await sessions.ClearTrustAsync(userId, ct);
        }, cancellationToken);

    /// <summary>
    /// Saves the new account stamp and ends sessions in the same transaction, locking the account first. When this
    /// request's session stays (<paramref name="keepCurrent"/>), it is checked after the lock: a sign-out that committed
    /// first has ended it, and the request must not get a token for it (<see cref="SessionExpiredException"/>, nothing saved).
    /// </summary>
    public Task SaveAndEndSessionsAsync(_Identity user, bool keepCurrent, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await unitOfWork.SaveChangesAsync(ct);
            if (keepCurrent)
            {
                await EnsureCallerSessionActiveAsync(await CurrentSessionAsync(ct), ct);
            }

            await EndSessionsAsync(user, keepCurrent, ct);
        }, cancellationToken);

    /// <summary>
    /// Only after the new account stamp was written in the transaction (the write holds the account row lock): a sign-out
    /// of this request's own device that committed first is visible now, and one that starts later waits for the lock.
    /// An access token for an ended session would carry the newest stamp and outlive the sign-out.
    /// </summary>
    private async Task EnsureCallerSessionActiveAsync(Guid? current, CancellationToken cancellationToken)
    {
        if (current is { } id && !await sessions.IsActiveAsync(id, Now, cancellationToken))
        {
            throw new SessionExpiredException();
        }
    }

    /// <summary>
    /// Signs devices out from the settings (D-U7): one device (<paramref name="sessionId"/>) or every other one (null).
    /// The new account stamp is written first and the tokens are revoked after it, in one transaction: the write waits for
    /// a renewal that is committing its new refresh token (which then is revoked too), and a renewal that starts later is
    /// refused by the stamp. Revoking first would let that renewal leave a working token of the signed-out device.
    /// Returns how many sessions ended; 0 changes nothing (no new stamp, no message).
    /// </summary>
    public async Task<int> SignOutDevicesAsync(_Identity user, Guid? sessionId, CancellationToken cancellationToken)
    {
        var current = await CurrentSessionAsync(cancellationToken);
        var browser = sessionService.CurrentBrowserHash();
        var ended = 0;
        try
        {
            await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                user.RenewSessions(Now);
                await unitOfWork.SaveChangesAsync(ct);
                await EnsureCallerSessionActiveAsync(current, ct);
                ended = sessionId is { } id
                    ? await sessions.RevokeAsync(user.Id, id, Now, ct) ? 1 : 0
                    : await sessions.RevokeAllAsync(user.Id, current, browser, Now, ct);
                if (ended == 0)
                {
                    throw new NoSessionEndedException();
                }

                await PublishAccessChangedAsync(user, reissueCurrent: false, ct);
                await unitOfWork.SaveChangesAsync(ct);
            }, cancellationToken);
        }
        catch (NoSessionEndedException)
        {
            // Rolled back with the transaction: the stamp stays as it was.
            return 0;
        }

        // This device gets a token with the new stamp; the signed-out ones renew theirs with the refresh token.
        sessionService.IssueAccessToken(user, current);
        return ended;
    }

    private sealed class NoSessionEndedException : Exception;

    /// <summary>
    /// Tells every service that tokens issued before now are stale (the entity's stamp was renewed): other devices are
    /// signed out at once (D-U7). With <paramref name="reissueCurrent"/> this request gets a token with the new stamp.
    /// </summary>
    public async Task PublishAccessChangedAsync(_Identity user, bool reissueCurrent, CancellationToken cancellationToken)
    {
        await publisher.PublishAsync(new UserAccessChanged(user.Id, user.AccessStamp, user.AccessChangedAt ?? Now), cancellationToken);
        if (reissueCurrent)
        {
            sessionService.IssueAccessToken(user, await CurrentSessionAsync(cancellationToken));
        }
    }

    /// <summary>
    /// Saves a change of the account stamp that ends no session, and gives this request's device the new token, only if
    /// its session is still active after the account row was locked by the write (see <see cref="EnsureCallerSessionActiveAsync"/>).
    /// </summary>
    public async Task SaveAndReissueCurrentAsync(_Identity user, CancellationToken cancellationToken)
    {
        var current = await CurrentSessionAsync(cancellationToken);
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await unitOfWork.SaveChangesAsync(ct);
            await EnsureCallerSessionActiveAsync(current, ct);
        }, cancellationToken);
        sessionService.IssueAccessToken(user, current);
    }

    /// <summary>This request's device gets a token with the user's current stamp.</summary>
    public async Task IssueCurrentTokenAsync(_Identity user, CancellationToken cancellationToken) =>
        sessionService.IssueAccessToken(user, await CurrentSessionAsync(cancellationToken));

    /// <summary>Tells other services to hide or show what the user shares (D-U8: guest pages of photo collections).</summary>
    public Task PublishSuspendedAsync(_Identity user, bool suspended, CancellationToken cancellationToken) =>
        publisher.PublishAsync(new Identity.Contracts.UserAccountSuspended(user.Id, suspended, Now), cancellationToken);

    /// <summary>Queues an account e-mail (outbox: it goes out with the next save).</summary>
    public Task NoticeAsync(_Identity user, AccountNoticeKind kind, CancellationToken cancellationToken, string? to = null,
        string? detail = null, DateTime? date = null) =>
        publisher.PublishAsync(new AccountNoticeEmail(
            Guid.CreateVersion7(),
            to ?? user.Email,
            kind,
            Language: PreferenceValues.ToValue(user.Preferences?.Language ?? UserPreferences.DefaultLanguage),
            Date: date,
            Detail: detail,
            SecurityUrl: string.IsNullOrWhiteSpace(links.Value.ForgotPasswordUrl) ? null : links.Value.ForgotPasswordUrl),
            cancellationToken);

    /// <summary>
    /// <see cref="NoticeAsync"/> of a change that already happened, with its own "To nie ja" link (mockup d3): the link row is
    /// written by the next save, Mailer asks Identity for its secret when it sends.
    /// </summary>
    public Task NoticeAsync(_Identity user, ITwoFactorDisableRepository? requests, AccountNoticeKind kind,
        CancellationToken cancellationToken) =>
        requests is null
            ? NoticeAsync(user, kind, cancellationToken)
            : TwoFactorDisableRules.QueueNoticeWithNotMeAsync(requests, publisher, user, kind, Now,
                string.IsNullOrWhiteSpace(links.Value.ForgotPasswordUrl) ? null : links.Value.ForgotPasswordUrl, null, cancellationToken, client);

    /// <summary>Queues an e-mail with a link (the token is issued in the background, <see cref="Messages.SendAccountEmail"/>).</summary>
    public Task SendLinkAsync(_Identity user, Messages.AccountEmailKind kind, CancellationToken cancellationToken) =>
        publisher.PublishAsync(new Messages.SendAccountEmail(Guid.CreateVersion7(), user.Id, kind), cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => unitOfWork.SaveChangesAsync(cancellationToken);
}
