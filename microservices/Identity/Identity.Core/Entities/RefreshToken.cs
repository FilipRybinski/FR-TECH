namespace Identity.Core.Entities;

/// <summary>
/// A long-lived token that renews the short session JWT (docs/archive/CLEANUP-AND-SESSION.md § 4). Only the SHA-256 hash
/// of the token is stored. Every renewal replaces the token with a new one of the same <see cref="FamilyId"/>
/// (one sign-in on one device); a replaced token used again means it was copied, and the whole family is revoked.
/// </summary>
public sealed class RefreshToken
{
    public const int TokenHashLength = 64;

    private RefreshToken()
    {
    }

    public RefreshToken(Guid userId, Guid familyId, string tokenHash, bool rememberMe, DateTime createdAt,
        DateTime expiresAt, DateTime familyExpiresAt)
    {
        if (tokenHash.Length != TokenHashLength)
        {
            throw new ArgumentException("The token hash must be a hex SHA-256.", nameof(tokenHash));
        }

        if (expiresAt <= createdAt || familyExpiresAt < expiresAt)
        {
            throw new ArgumentException("A refresh token must expire after it is created and not after its family.");
        }

        Id = Guid.CreateVersion7();
        UserId = userId;
        FamilyId = familyId;
        TokenHash = tokenHash;
        RememberMe = rememberMe;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
        FamilyExpiresAt = familyExpiresAt;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }

    /// <summary>All tokens of one sign-in; revoked together.</summary>
    public Guid FamilyId { get; private set; }

    public string TokenHash { get; private set; } = string.Empty;

    /// <summary>"Zapamiętaj mnie": a persistent cookie with the longer lifetime instead of a browser-session cookie.</summary>
    public bool RememberMe { get; private set; }

    public DateTime CreatedAt { get; private set; }

    /// <summary>End of this token (sliding: each renewal sets a new one).</summary>
    public DateTime ExpiresAt { get; private set; }

    /// <summary>Hard end of the sign-in: no renewal goes past it, then the password is needed again.</summary>
    public DateTime FamilyExpiresAt { get; private set; }

    public DateTime? ReplacedAt { get; private set; }
    public Guid? ReplacedById { get; private set; }
    public DateTime? RevokedAt { get; private set; }

    public bool IsRevoked => RevokedAt is not null;
    public bool IsReplaced => ReplacedAt is not null;
    public bool IsExpiredAt(DateTime now) => ExpiresAt <= now || FamilyExpiresAt <= now;
}
