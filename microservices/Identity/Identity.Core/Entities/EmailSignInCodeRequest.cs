namespace Identity.Core.Entities;

/// <summary>A request recorded by Identity before it queues the work. It can issue at most one code.</summary>
public sealed class EmailSignInCodeRequest(Guid id, string email, DateTime expiresAt, bool admitted = false, string? language = null)
{
    public Guid Id { get; private set; } = id;
    public string Email { get; private set; } = email;
    public DateTime ExpiresAt { get; private set; } = expiresAt;
    public Guid? UserId { get; private set; }
    public Guid? AccessStamp { get; private set; }
    public DateTime? IssuedAt { get; private set; }

    /// <summary>The language of the page that asked, for a mail to an address without an account (null: an old request).</summary>
    public string? Language { get; private set; } = language;

    /// <summary>The caller's shared limits were taken and the mail may go out (false: an old request or a refused one).</summary>
    public bool Admitted { get; private set; } = admitted;

    /// <summary>The request is for registration, not for signing in to an account.</summary>
    public bool ForSignUp { get; private set; }
}
