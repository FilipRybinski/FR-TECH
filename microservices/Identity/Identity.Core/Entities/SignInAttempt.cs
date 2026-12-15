namespace Identity.Core.Entities;

/// <summary>
/// Failed checks for one credential category and one sign-in scope. Unknown browsers use an address-scoped counter,
/// including addresses without accounts. Written only with single SQL statements by the repository; see
/// <see cref="Configuration.SignInThrottlingConfiguration"/>.
/// </summary>
public sealed class SignInAttempt
{
    public const int KeyMaxLength = 256;

    private SignInAttempt()
    {
    }

    /// <summary>Identifies the credential category and address or known browser.</summary>
    public string Key { get; private set; } = string.Empty;

    /// <summary>Failures since <see cref="WindowStartedAt"/>.</summary>
    public int FailedCount { get; private set; }

    public DateTime WindowStartedAt { get; private set; }

    /// <summary>Checks using this counter are refused until then.</summary>
    public DateTime? LockedUntil { get; private set; }

    /// <summary>Reservations in the order they were granted. Zero represents a legacy failure.</summary>
    public long[] Reservations { get; private set; } = [];

    /// <summary>The reservation that started this lockout, or null for a legacy lockout.</summary>
    public long? LockReservation { get; private set; }
}
