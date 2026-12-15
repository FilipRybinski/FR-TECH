namespace Identity.Core.Entities;

public enum SignUpMethod
{
    Code = 1,
    Link = 2,
}

/// <summary>
/// A pending registration for one address (plan "code = sign in or sign up"). It proves control of the mailbox and nothing
/// else: no password, no consent, no profile. There is one row per address; a new request replaces the previous one
/// (a newer generation), so an older code or link stops working. Written only with single SQL statements by the repository.
/// </summary>
public sealed class SignUpTicket
{
    public const int LanguageMaxLength = 8;
    public const int HashLength = 32;
    public const int KeyProtectedMaxLength = 512;

    private SignUpTicket()
    {
    }

    /// <summary>The normalized address.</summary>
    public string Email { get; private set; } = string.Empty;

    /// <summary>The caller's operation that issued this generation; a retry of it changes nothing.</summary>
    public Guid RequestId { get; private set; }

    public SignUpMethod Method { get; private set; }

    public string Language { get; private set; } = string.Empty;

    /// <summary>
    /// HMAC of the six-digit code (method <see cref="SignUpMethod.Code"/>), purpose-prefixed; never the code. Null until
    /// Mailer asks for the code: the ticket is made by the worker, the secret only when the mail is sent.
    /// </summary>
    public byte[]? CodeHash { get; private set; }

    /// <summary>The random HMAC key of <see cref="CodeHash"/>, encrypted with data protection; set together with it.</summary>
    public string? KeyProtected { get; private set; }

    /// <summary>Hash of the link secret (method <see cref="SignUpMethod.Link"/>); unique. Null until Mailer asks for the link.</summary>
    public byte[]? SecretHash { get; private set; }

    /// <summary>Guesses of the code that were reserved; the code is dead after the limit.</summary>
    public int Attempts { get; private set; }

    public DateTime CreatedAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }
    public DateTime? ConsumedAt { get; private set; }
}
