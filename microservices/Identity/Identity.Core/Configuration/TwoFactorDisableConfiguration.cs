namespace Identity.Core.Configuration;

/// <summary>
/// Section <c>TwoFactorDisableConfiguration</c> (docs/ARCHITECTURE.md, D1): the self-service switch-off of two-step
/// verification after a delay. The feature is off by default. The delays have floors that are checked when the service starts
/// (<see cref="Validate"/>): a trusted browser may wait no less than 72 hours, anything else no less than 7 days.
/// </summary>
public sealed class TwoFactorDisableConfiguration
{
    public static readonly TimeSpan MinTrustedDelay = TimeSpan.FromHours(72);
    public static readonly TimeSpan MinUntrustedDelay = TimeSpan.FromDays(7);

    /// <summary>Feature switch; while off no request can be made or executed (existing requests wait).</summary>
    public bool Enabled { get; set; }

    /// <summary>Delay for a request made with the password from a browser that is trusted for the account.</summary>
    public TimeSpan TrustedDelay { get; set; } = TimeSpan.FromHours(72);

    /// <summary>Delay for every other request (no password, unknown password, unknown or untrusted browser).</summary>
    public TimeSpan UntrustedDelay { get; set; } = TimeSpan.FromDays(14);

    /// <summary>How long the one-time link of the mailbox proof works.</summary>
    public TimeSpan ProofLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How long a "To nie ja" link works, counted from the moment its mail is sent.</summary>
    public TimeSpan NotMeLifetime { get; set; } = TimeSpan.FromDays(7);

    /// <summary>A new request is refused for this long after the previous one was cancelled.</summary>
    public TimeSpan CooldownAfterCancel { get; set; } = TimeSpan.FromHours(24);

    /// <summary>At most this many requests in <see cref="Window"/>.</summary>
    public int MaxRequestsInWindow { get; set; } = 3;

    public TimeSpan Window { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Minimum time between two mailbox-proof mails for one account.</summary>
    public TimeSpan LinkRequestCooldown { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How often the background executor looks for requests that are due.</summary>
    public TimeSpan ExecutorInterval { get; set; } = TimeSpan.FromMinutes(1);

    public int ExecutorBatchSize { get; set; } = 50;

    /// <summary>Whether the values are acceptable; the service does not start otherwise (Z4).</summary>
    public static bool Validate(TwoFactorDisableConfiguration c) =>
        c.TrustedDelay >= MinTrustedDelay
        && c.UntrustedDelay >= MinUntrustedDelay
        && c.UntrustedDelay >= c.TrustedDelay
        && c.ProofLifetime > TimeSpan.Zero && c.ProofLifetime <= TimeSpan.FromMinutes(15)
        && c.NotMeLifetime > TimeSpan.Zero && c.NotMeLifetime <= TimeSpan.FromDays(7)
        && c.CooldownAfterCancel >= TimeSpan.Zero
        && c.MaxRequestsInWindow > 0
        && c.Window > TimeSpan.Zero
        && c.LinkRequestCooldown >= TimeSpan.Zero
        && c.ExecutorInterval > TimeSpan.Zero
        && c.ExecutorBatchSize > 0;
}
