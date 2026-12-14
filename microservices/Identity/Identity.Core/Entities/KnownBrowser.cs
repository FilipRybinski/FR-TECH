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
}
