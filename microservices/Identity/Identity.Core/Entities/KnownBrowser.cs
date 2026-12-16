namespace Identity.Core.Entities;

/// <summary>
/// A browser the user has signed in from (docs/ARCHITECTURE.md § 3.2 D-U10): the SHA-256 of the random value of the
/// <c>browser_id</c> cookie, per account. A sign-in from a pair (user, browser) that is not here triggers one
/// "new sign-in" e-mail. Only the hash is stored; written with a single SQL statement by the session repository.
/// </summary>
public sealed class KnownBrowser
{
    /// <summary>
    /// How long the cookie lives, renewed on every sign-in. 400 days is the longest lifetime browsers honour (Chrome
    /// caps it there), so a longer value would only be cut. A row is forgotten after the same time without a sign-in:
    /// its cookie is gone by then.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(400);

    /// <summary>Hex length of a SHA-256 hash.</summary>
    public const int HashLength = 64;

    private KnownBrowser()
    {
    }

    public Guid UserId { get; private set; }

    /// <summary>Lowercase hex SHA-256 of the cookie value.</summary>
    public string BrowserHash { get; private set; } = string.Empty;

    public DateTime FirstSeenAt { get; private set; }

    public DateTime LastSeenAt { get; private set; }

    /// <summary>
    /// D1: the browser is trusted only after the SECOND step of a sign-in (authenticator or backup code) was passed in it.
    /// Null when it is not trusted. Trust is a property of the row, so it is deleted with the row and cleared on its own.
    /// </summary>
    public DateTime? TrustedAt { get; private set; }

    /// <summary>The last second-step verification in this browser (renews the idle window).</summary>
    public DateTime? TrustLastUsedAt { get; private set; }

    /// <summary>A short, non-identifying description for the list of trusted browsers ("Chrome · Windows").</summary>
    public string? TrustLabel { get; private set; }

    /// <summary>Trust ends after this long without a second step in the browser.</summary>
    public static readonly TimeSpan TrustIdleLifetime = TimeSpan.FromDays(30);

    /// <summary>Trust ends this long after it was granted, however often it was used.</summary>
    public static readonly TimeSpan TrustAbsoluteLifetime = TimeSpan.FromDays(90);

    public const int TrustLabelLength = 100;

    /// <summary>Trust is valid at <paramref name="now"/>: used within 30 days and granted within 90 days (computed, no clean-up needed).</summary>
    public static bool IsTrusted(DateTime? trustedAt, DateTime? lastUsedAt, DateTime now) =>
        trustedAt is { } granted && lastUsedAt is { } used
        && now - used <= TrustIdleLifetime && now - granted <= TrustAbsoluteLifetime;

    public bool IsTrustedAt(DateTime now) => IsTrusted(TrustedAt, TrustLastUsedAt, now);
}
