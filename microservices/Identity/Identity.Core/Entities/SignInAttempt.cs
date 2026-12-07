namespace Identity.Core.Entities;

/// <summary>
/// Failed sign-ins for one e-mail address (also for addresses without an account, so a lockout does not reveal
/// which accounts exist). Written only with single SQL statements by the repository; see
/// <see cref="Configuration.SignInThrottlingConfiguration"/>.
/// </summary>
public sealed class SignInAttempt
{
    public const int KeyMaxLength = 256;

    private SignInAttempt()
    {
    }

    /// <summary>The normalized e-mail address.</summary>
    public string Key { get; private set; } = string.Empty;

    /// <summary>Failures since <see cref="WindowStartedAt"/>.</summary>
    public int FailedCount { get; private set; }

    public DateTime WindowStartedAt { get; private set; }

    /// <summary>Sign-in for this address is refused until then.</summary>
    public DateTime? LockedUntil { get; private set; }
}
