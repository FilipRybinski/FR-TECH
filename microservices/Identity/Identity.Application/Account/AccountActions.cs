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
    IOptions<AccountLinksConfiguration> links)
{
    public DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <exception cref="UserNotFoundException">The account does not exist or is deleted.</exception>
    public async Task<_Identity> LoadAsync(Guid userId, CancellationToken cancellationToken) =>
        await accounts.GetForUpdateAsync(userId, cancellationToken) ?? throw new UserNotFoundException();

    /// <summary>
    /// The current password of a confirming dialog (§ 3a). A wrong one counts toward the sign-in limit of the address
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

        var key = SignInThrottle.KeyFor(user.Email);
        await throttle.EnsureAllowedAsync(key, cancellationToken);
        if (string.IsNullOrEmpty(password) || passwords.Verify(password, user.Password) is PasswordVerification.Failed)
        {
            await throttle.RegisterFailureAsync(key, cancellationToken);
            throw new InvalidPasswordException();
        }
    }

    /// <summary>A wrong code of a settings dialog counts like a wrong password.</summary>
    public async Task RegisterFailedCodeAsync(_Identity user, CancellationToken cancellationToken)
    {
        var key = SignInThrottle.KeyFor(user.Email);
        await throttle.RegisterFailureAsync(key, cancellationToken);
        throw new InvalidTwoFactorCodeException();
    }

    public Task EnsureCodesAllowedAsync(_Identity user, CancellationToken cancellationToken) =>
        throttle.EnsureAllowedAsync(SignInThrottle.KeyFor(user.Email), cancellationToken);

    public string Secure(string password) => passwords.Secure(password);

    public Task<Guid?> CurrentSessionAsync(CancellationToken cancellationToken) => sessionService.CurrentSessionIdAsync(cancellationToken);

    /// <summary>
    /// Ends every other session (<paramref name="keepCurrent"/>) or all of them, and forgets the browsers of the account
    /// (this request's browser stays known when its session stays), so a sign-in after a reset alerts again (D-A2).
    /// </summary>
    public async Task<int> EndSessionsAsync(_Identity user, bool keepCurrent, CancellationToken cancellationToken)
    {
        var current = keepCurrent ? await CurrentSessionAsync(cancellationToken) : null;
        var browser = keepCurrent ? sessionService.CurrentBrowserHash() : null;
        return await sessions.RevokeAllAsync(user.Id, current, browser, Now, cancellationToken);
    }

    /// <summary>Saves the new account stamp and ends sessions in the same transaction, locking the account first.</summary>
    public Task SaveAndEndSessionsAsync(_Identity user, bool keepCurrent, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await unitOfWork.SaveChangesAsync(ct);
            await EndSessionsAsync(user, keepCurrent, ct);
        }, cancellationToken);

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

    /// <summary>Queues an e-mail with a link (the token is issued in the background, <see cref="Messages.SendAccountEmail"/>).</summary>
    public Task SendLinkAsync(_Identity user, Messages.AccountEmailKind kind, CancellationToken cancellationToken) =>
        publisher.PublishAsync(new Messages.SendAccountEmail(Guid.CreateVersion7(), user.Id, kind), cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => unitOfWork.SaveChangesAsync(cancellationToken);
}
