namespace Identity.Core.Entities;

public enum TwoFactorDisableLinkKind
{
    /// <summary>The one-time proof of the mailbox that starts a request.</summary>
    MailboxProof = 1,

    /// <summary>"To nie ja": cancels a request and secures the account. One per mail.</summary>
    NotMe = 2,

    /// <summary>
    /// "To nie ja" of a mail about a change that already happened (password changed, two-step verification switched off).
    /// Same page and same securing as <see cref="NotMe"/>; it belongs to no request and is valid while the account exists.
    /// </summary>
    NotMeChange = 3,
}

/// <summary>
/// A link of the D1 flow. Its id is the id of the mail that carries it. The row is made together with the mail; the secret
/// exists only after Mailer asks for it right before sending (the plaintext is never stored: only its hash). The row does not
/// depend on the account's stamp, so a "To nie ja" link keeps working after a password change.
/// </summary>
public sealed class TwoFactorDisableLink
{
    public const int HashLength = 32;

    private TwoFactorDisableLink()
    {
    }

    public TwoFactorDisableLink(Guid id, Guid userId, TwoFactorDisableLinkKind kind, Guid? requestId, DateTime now)
    {
        Id = id;
        UserId = userId;
        Kind = kind;
        RequestId = requestId;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public TwoFactorDisableLinkKind Kind { get; private set; }

    /// <summary>The request a "To nie ja" link belongs to; for the mailbox proof the request it started (null before).</summary>
    public Guid? RequestId { get; private set; }

    public byte[]? SecretHash { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? IssuedAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }
    public DateTime? UsedAt { get; private set; }

    /// <summary>Stores the hash of a new secret (a retry replaces the earlier one) and the end of its validity.</summary>
    public void Issue(byte[] secretHash, DateTime now, TimeSpan lifetime)
    {
        SecretHash = secretHash;
        IssuedAt = now;
        ExpiresAt = now + lifetime;
    }

    public bool IsUsableAt(DateTime now) => UsedAt is null && SecretHash is not null && ExpiresAt is { } end && end > now;

    public void MarkUsed(DateTime now) => UsedAt = now;

    /// <summary>
    /// The mailbox proof that started a request remembers it: the same link later shows what became of it and can cancel it
    /// while it waits (the page after "Poproś o wyłączenie").
    /// </summary>
    public void AttachRequest(Guid requestId) => RequestId = requestId;
}
