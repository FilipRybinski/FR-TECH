namespace Identity.Core.Entities;

/// <summary>
/// The current one-time sign-in code of an account (docs/ARCHITECTURE.md § 3.2 D-U11): one row per account, so a new
/// request replaces (invalidates) the previous code. Keyed by the account and bound to <see cref="AccessStamp"/>, the state
/// of the account when the code was made: every statement on the row checks the account still has that stamp, so an address
/// change (or a new password, a block, a deletion) kills the code even if a write races with it. The code itself is never stored: <see cref="CodeHash"/> is an HMAC-SHA256 made with a random key that
/// is kept encrypted (<see cref="KeyProtected"/>), so a copy of this table alone cannot be turned back into codes.
/// Written only with single SQL statements by the repository, so parallel requests count and consume correctly.
/// </summary>
public sealed class EmailSignInCode
{
    public const int HashLength = 32;
    public const int KeyProtectedMaxLength = 512;

    private EmailSignInCode()
    {
    }

    public Guid UserId { get; private set; }

    /// <summary>Id of the queued request that made the code: a retried request replaces its own code instead of hitting the cooldown.</summary>
    public Guid RequestId { get; private set; }

    public byte[] CodeHash { get; private set; } = [];

    /// <summary>The HMAC key of <see cref="CodeHash"/>, encrypted with the application's data protection.</summary>
    public string KeyProtected { get; private set; } = string.Empty;

    public DateTime CreatedAt { get; private set; }

    public DateTime ExpiresAt { get; private set; }

    /// <summary>Guesses made against the current code (right or wrong), see <see cref="Configuration.SignInCodeConfiguration.MaxAttempts"/>.</summary>
    public int Attempts { get; private set; }

    public DateTime? ConsumedAt { get; private set; }

    /// <summary>Codes made in the current send window (the hourly limit per account).</summary>
    public int IssuedCount { get; private set; }

    public DateTime IssueWindowStartedAt { get; private set; }

    /// <summary>The <c>AccessStamp</c> of the account when the code was made; the code works only while the account has it.</summary>
    public Guid AccessStamp { get; private set; }

    /// <summary>Codes made in the current day window (the daily limit per account).</summary>
    public int DailyCount { get; private set; }

    public DateTime DailyWindowStartedAt { get; private set; }
}

/// <summary>What the repository returns for one guess: enough to check the code, never the code.</summary>
public sealed class EmailSignInCodeSecret
{
    public Guid RequestId { get; set; }
    public byte[] CodeHash { get; set; } = [];
    public string KeyProtected { get; set; } = string.Empty;
}
