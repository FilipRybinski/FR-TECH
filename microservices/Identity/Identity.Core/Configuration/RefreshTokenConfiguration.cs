namespace Identity.Core.Configuration;

/// <summary>Section <c>RefreshTokenConfiguration</c> of Identity's appsettings (docs/archive/CLEANUP-AND-SESSION.md § 4, D-S1).</summary>
public sealed class RefreshTokenConfiguration
{
    /// <summary>Without "Zapamiętaj mnie": the session ends this long after the last renewal (and when the browser closes).</summary>
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromDays(1);

    /// <summary>With "Zapamiętaj mnie": a persistent cookie, valid this long after the last renewal.</summary>
    public TimeSpan RememberMeLifetime { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Hard limit of one sign-in, however often it is renewed.</summary>
    public TimeSpan AbsoluteLifetime { get; set; } = TimeSpan.FromDays(90);

    /// <summary>
    /// A token replaced less than this long ago still renews the session (without a new refresh token): two tabs or
    /// parallel requests may renew at the same moment, and the browser already holds the newer cookie.
    /// </summary>
    public TimeSpan ReuseGracePeriod { get; set; } = TimeSpan.FromSeconds(30);

    public string CookieName { get; set; } = "refresh_token";

    /// <summary>The cookie goes only to Identity (Gateway prefix), never to other services.</summary>
    public string CookiePath { get; set; } = "/Identity";

    /// <summary>Expired, replaced and revoked tokens are deleted this long after they stopped working.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);

    /// <summary>Ended and signed-out sessions (D-U7) are deleted this long after they ended.</summary>
    public TimeSpan SessionRetention { get; set; } = TimeSpan.FromDays(30);
}
