using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

/// <summary>
/// Sign-in sessions: a short JWT (cookie <c>token</c>) renewed by a refresh token with rotation and reuse detection
/// (docs/ARCHITECTURE.md § 3.1). The account state is read again on every renewal, so a block, a deletion or
/// a role change applies to the next token.
/// </summary>
public sealed class SessionService(
    IRefreshTokenRepository refreshTokens,
    IUserSessionRepository sessions,
    NewSignInAlert signInAlert,
    IRequestClient client,
    IUserIdentityRepository users,
    IAuthenticator authenticator,
    IHttpContextTokenService cookies,
    TimeProvider timeProvider,
    IOptions<RefreshTokenConfiguration> options,
    ILogger<SessionService> logger)
{
    private RefreshTokenConfiguration Configuration => options.Value;
    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Starts a new session on this device (a new token family, shown in the settings as one device, D-U7) and sets
    /// the cookies. A sign-in from a browser the account has not used before also queues the "new sign-in" e-mail
    /// (D-U10); the e-mail, the session and the browser record are saved together, and the browser cookie is set only
    /// after that succeeded. The very first sign-in of an account (<paramref name="firstSignIn"/>) saves its browser
    /// without the e-mail (D-A2).
    /// </summary>
    public async Task StartAsync(_Identity user, bool rememberMe, SessionMethod method, TwoFactorDecision twoFactor,
        bool firstSignIn, bool secondStepVerified, CancellationToken cancellationToken)
    {
        var now = Now;
        var raw = RefreshTokenValue.Create();
        var familyId = Guid.CreateVersion7();
        var token = new RefreshToken(user.Id, familyId, RefreshTokenValue.Hash(raw), rememberMe, now,
            now + Lifetime(rememberMe), now + Configuration.AbsoluteLifetime);
        var session = new UserSession(familyId, user.Id, method, UserAgentParser.Parse(client.UserAgent), client.IpAddress,
            now, token.FamilyExpiresAt);

        // Malformed, empty or foreign-shaped values are no identifier: the browser gets a fresh one and counts as new.
        var browserId = BrowserId.Validate(cookies.ReadBrowserId()) ?? BrowserId.Create();
        // Saved only while the account still has the state this sign-in was decided in (user.AccessStamp), checked in the
        // transaction that writes the session and the refresh token.
        await sessions.StartAsync(session, token, user.AccessStamp, twoFactor, BrowserId.Hash(browserId), firstSignIn,
            secondStepVerified, secondStepVerified ? TrustLabel(session) : null,
            ct => signInAlert.QueueAsync(user, session, ct), cancellationToken);

        IssueAccessToken(user, familyId);
        cookies.SetRefreshToken(raw, rememberMe ? token.ExpiresAt : null);
        cookies.SetBrowserId(browserId, now + KnownBrowser.Lifetime);
    }

    /// <summary>"Chrome · Windows": enough to recognise the browser in the list, nothing that identifies the person.</summary>
    private static string TrustLabel(UserSession session) => $"{session.Browser} · {session.Os}";

    /// <summary>The hash of this request's valid <c>browser_id</c> cookie, null when there is none.</summary>
    public string? CurrentBrowserHash() =>
        BrowserId.Validate(cookies.ReadBrowserId()) is { } browserId ? BrowserId.Hash(browserId) : null;

    /// <summary>
    /// Renews the session from the refresh cookie: a new JWT and, unless another request has just done it, a new
    /// refresh token. Null when there is no usable refresh token (the cookies are removed when one was sent).
    /// </summary>
    /// <exception cref="AccountBlockedException">The account is blocked; its sessions are ended.</exception>
    public async Task<_Identity?> RenewAsync(CancellationToken cancellationToken)
    {
        if (cookies.ReadRefreshToken() is not { Length: > 0 } raw)
        {
            return null;
        }

        var now = Now;
        var token = await refreshTokens.GetByHashAsync(RefreshTokenValue.Hash(raw), cancellationToken);
        if (token is null || token.IsRevoked || token.IsExpiredAt(now))
        {
            cookies.Remove();
            return null;
        }

        if (token.IsReplaced && now - token.ReplacedAt > Configuration.ReuseGracePeriod)
        {
            // A token that was already exchanged comes back: someone has a copy. End the whole sign-in.
            logger.LogWarning("Reused refresh token of user {UserId}, family {FamilyId} revoked", token.UserId, token.FamilyId);
            await refreshTokens.RevokeFamilyAsync(token.FamilyId, now, cancellationToken);
            cookies.Remove();
            return null;
        }

        var user = await users.GetSessionUserAsync(token.UserId, cancellationToken);
        if (user is null)
        {
            await refreshTokens.RevokeFamilyAsync(token.FamilyId, now, cancellationToken);
            cookies.Remove();
            return null;
        }

        if (user.IsBlockedAt(now))
        {
            await refreshTokens.RevokeAllForUserAsync(user.Id, now, cancellationToken);
            cookies.Remove();
            throw new AccountBlockedException(user.BlockedUntil, user.ShowBlockReason ? user.BlockReason : null);
        }

        if (user.IsDeactivated)
        {
            // Deactivation ends every session (D-U8); only signing in again (with "Aktywuj konto") brings it back.
            await refreshTokens.RevokeAllForUserAsync(user.Id, now, cancellationToken);
            cookies.Remove();
            return null;
        }

        // Within the grace period (a parallel renewal won): only a new JWT, the browser already has the newer refresh cookie.
        var rotated = false;
        if (!token.IsReplaced)
        {
            var expiresAt = Min(now + Lifetime(token.RememberMe), token.FamilyExpiresAt);
            var newRaw = RefreshTokenValue.Create();
            var replacement = new RefreshToken(user.Id, token.FamilyId, RefreshTokenValue.Hash(newRaw), token.RememberMe,
                now, expiresAt, token.FamilyExpiresAt);
            switch (await refreshTokens.TryReplaceAsync(token.Id, replacement, user.AccessStamp, now, cancellationToken))
            {
                case RefreshReplacement.Replaced:
                    cookies.SetRefreshToken(newRaw, token.RememberMe ? expiresAt : null);
                    rotated = true;
                    break;
                case RefreshReplacement.AccountChanged:
                    cookies.Remove();
                    return null;
            }
        }

        if (!rotated && !await refreshTokens.CanRenewDuringGraceAsync(token.Id, user.Id, user.AccessStamp,
                now, Configuration.ReuseGracePeriod, cancellationToken))
        {
            cookies.Remove();
            return null;
        }

        await sessions.TouchAsync(token.FamilyId, now, LastSeenResolution, cancellationToken);
        IssueAccessToken(user, token.FamilyId);
        return user;
    }

    /// <summary>The session of this request's refresh cookie (its token family), or null.</summary>
    public async Task<Guid?> CurrentSessionIdAsync(CancellationToken cancellationToken)
    {
        if (await cookies.ReadSessionAsync() is { SessionId: { } sid })
        {
            return sid;
        }

        return cookies.ReadRefreshToken() is { Length: > 0 } raw
            && await refreshTokens.GetByHashAsync(RefreshTokenValue.Hash(raw), cancellationToken) is { } token
            ? token.FamilyId
            : null;
    }

    /// <summary>Precision of "ostatnia aktywność" in the list of sessions.</summary>
    public static readonly TimeSpan LastSeenResolution = TimeSpan.FromMinutes(1);

    /// <summary>Signs out on this device: revokes the token family of the cookie and removes the cookies.</summary>
    public async Task EndAsync(CancellationToken cancellationToken)
    {
        if (cookies.ReadRefreshToken() is { Length: > 0 } raw
            && await refreshTokens.GetByHashAsync(RefreshTokenValue.Hash(raw), cancellationToken) is { } token)
        {
            await refreshTokens.RevokeFamilyAsync(token.FamilyId, Now, cancellationToken);
        }

        cookies.Remove();
    }

    /// <summary>Sets a JWT with the user's current role, access stamp, denied modules and session.</summary>
    public void IssueAccessToken(_Identity user, Guid? sessionId) =>
        cookies.Set(authenticator.CreateToken(user.Id, user.Role.Name, user.AccessStamp,
            user.DeniedModules.Select(m => m.Module), sessionId));

    private TimeSpan Lifetime(bool rememberMe) => rememberMe ? Configuration.RememberMeLifetime : Configuration.Lifetime;

    private static DateTime Min(DateTime a, DateTime b) => a <= b ? a : b;
}
