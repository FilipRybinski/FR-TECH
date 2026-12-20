namespace Identity.Core.Entities;

/// <summary>
/// "Ten adres ma już konto": a Google sign-in whose verified address already belongs to an account that is not connected to
/// Google. Nothing is linked by the address alone; the request waits (10 minutes, one use, only in the browser that holds its
/// secret) until the owner signs in the usual way, with the second step when the account has one, and confirms. Only the hash of
/// the secret is stored.
/// </summary>
public sealed class GoogleLinkRequest
{
    public const int HashLength = 32;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private GoogleLinkRequest()
    {
    }

    public GoogleLinkRequest(Guid userId, string subject, string email, byte[] secretHash, DateTime now)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        Subject = subject;
        Email = email;
        SecretHash = secretHash;
        CreatedAt = now;
        ExpiresAt = now + Lifetime;
    }

    public Guid Id { get; private set; }

    /// <summary>The FR-TECH account that owns the address.</summary>
    public Guid UserId { get; private set; }

    /// <summary>Google's stable id (<c>sub</c>) of the account to connect.</summary>
    public string Subject { get; private set; } = string.Empty;

    public string Email { get; private set; } = string.Empty;
    public byte[] SecretHash { get; private set; } = [];
    public DateTime CreatedAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }
    public DateTime? UsedAt { get; private set; }

    public bool IsExpiredAt(DateTime now) => ExpiresAt <= now;
}
