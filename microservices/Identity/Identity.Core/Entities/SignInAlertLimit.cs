namespace Identity.Core.Entities;

/// <summary>
/// How many "new sign-in" e-mails an account got in the current window (docs/ARCHITECTURE.md § 3.2 D-U10, D-A3): one row
/// per account, independent of the browser cookie and of the address a request comes from, so signing in again and again
/// from fresh browsers cannot be used to flood a mailbox. Written with a single SQL statement by the session repository.
/// </summary>
public sealed class SignInAlertLimit
{
    /// <summary>At most this many alerts per account within <see cref="Window"/>.</summary>
    public const int MaxAlerts = 3;

    /// <summary>The window starts with the first alert and, once it has passed, the next alert starts a new one.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(1);

    private SignInAlertLimit()
    {
    }

    public Guid UserId { get; private set; }

    public DateTime WindowStartedAt { get; private set; }

    public int SentCount { get; private set; }
}
