using Identity.Core.DTO;

namespace Identity.Application.Security;

/// <summary>The session token of the request, as far as its signature and expiry go.</summary>
/// <param name="AccessStamp">The stamp the token was issued with; null for tokens from before stamps existed.</param>
/// <param name="SessionId">The sign-in of the token (<c>session_id</c>); null for tokens from before sessions existed.</param>
public sealed record SessionToken(Guid UserId, string? AccessStamp, Guid? SessionId = null);

/// <summary>Claims of Identity's own (not shared with other services).</summary>
public static class SessionClaims
{
    /// <summary>Id of the sign-in (<see cref="Core.Entities.UserSession"/>), so the settings know "this device".</summary>
    public const string SessionId = "session_id";
}

/// <summary>The session cookies: <c>token</c> (short JWT) and the refresh token (docs/archive/CLEANUP-AND-SESSION.md § 4).</summary>
public interface IHttpContextTokenService
{
    /// <summary>Id of the user from a valid, current session cookie, or null for an anonymous request.</summary>
    Task<Guid?> AuthenticateAsync();

    /// <summary>
    /// The session cookie even when the user's access changed after it was issued (a stale token), so it can be
    /// renewed; null for an anonymous request or an invalid or expired token.
    /// </summary>
    Task<SessionToken?> ReadSessionAsync();

    /// <summary>Sets the JWT cookie (a browser-session cookie: the refresh token decides how long one stays signed in).</summary>
    void Set(JwtDto jwt);

    /// <summary>The raw refresh token from its cookie, or null.</summary>
    string? ReadRefreshToken();

    /// <param name="expiresAt">End of a persistent cookie ("Zapamiętaj mnie"); null = a browser-session cookie.</param>
    void SetRefreshToken(string token, DateTime? expiresAt);

    /// <summary>Removes both cookies.</summary>
    void Remove();
}
