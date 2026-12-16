using Identity.Core.Entities;

namespace Identity.Core.Repositories;

/// <summary>Sign-ins shown in the settings (D-U7); revoking one revokes its refresh tokens too.</summary>
public interface IUserSessionRepository
{
    /// <summary>
    /// Saves the session, refresh token and browser together. If the browser is new for the account and the account is
    /// under its limit of alerts (<see cref="SignInAlertLimit"/>), <paramref name="onNewBrowser"/> queues the alert on the
    /// same context before saving; over the limit the browser is not remembered, so a later sign-in alerts again.
    /// The first sign-in the account ever had (<paramref name="firstSignIn"/>) is the owner setting the account up, not a
    /// stranger: its browser is remembered silently, with no alert and without using the limit.
    /// The first statement of the transaction locks the account row (FOR SHARE) and checks it still has
    /// <paramref name="accessStamp"/>, the state the sign-in was decided in, and, unless <paramref name="twoFactor"/> is not applicable
    /// (Google), the same two-step state: its activation time is compared, because switching two-step verification on does not renew
    /// the stamp. A change that is committing waits for the transaction, so it ends the new session as well (an access change), or
    /// is the activation itself, which this session survives like any existing one; a change that committed first refuses the session.
    /// </summary>
    /// <exception cref="Exceptions.AccountChangedException">The account no longer has <paramref name="accessStamp"/>, or its two-step state is not <paramref name="twoFactor"/>; nothing was saved.</exception>
    Task StartAsync(UserSession session, RefreshToken token, Guid accessStamp, TwoFactorDecision twoFactor, string browserHash,
        bool firstSignIn, bool secondStepVerified, string? trustLabel, Func<CancellationToken, Task> onNewBrowser, CancellationToken cancellationToken);

    /// <summary>Withdraws the browser trust (D1) of every browser of the account; used wherever sessions of the account end for a security reason.</summary>
    Task ClearTrustAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Sessions that still work, newest activity first.</summary>
    Task<IReadOnlyList<UserSession>> GetActiveAsync(Guid userId, DateTime now, CancellationToken cancellationToken);

    Task<bool> IsActiveAsync(Guid sessionId, DateTime now, CancellationToken cancellationToken);

    /// <summary>Writes "last seen" unless it was written less than <paramref name="resolution"/> ago.</summary>
    Task TouchAsync(Guid sessionId, DateTime now, TimeSpan resolution, CancellationToken cancellationToken);

    /// <summary>Ends one session of the user; false when it is not theirs or already ended.</summary>
    Task<bool> RevokeAsync(Guid userId, Guid sessionId, DateTime now, CancellationToken cancellationToken);

    /// <summary>
    /// Ends every session of the user except <paramref name="keepSessionId"/> (null = all); returns how many. The browsers
    /// of the account are forgotten as well (D-A2), except <paramref name="keepBrowserHash"/>, the browser of the session
    /// that stays.
    /// </summary>
    Task<int> RevokeAllAsync(Guid userId, Guid? keepSessionId, string? keepBrowserHash, DateTime now, CancellationToken cancellationToken);

    /// <summary>Deletes sessions (and their tokens) that ended before <paramref name="before"/>.</summary>
    Task<int> DeleteEndedAsync(DateTime before, CancellationToken cancellationToken);
}
