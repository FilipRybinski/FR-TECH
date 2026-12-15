namespace Identity.Core.Configuration;

/// <summary>
/// Section <c>SignInCodeConfiguration</c>: sign-in with a code sent by e-mail (docs/ARCHITECTURE.md § 3.2 D-U11). All values
/// have defaults, so the section is optional. Wrong codes also count toward <see cref="SignInThrottlingConfiguration"/>
/// of the address, so asking for a new code does not give new guesses.
/// </summary>
public sealed class SignInCodeConfiguration
{
    public static readonly TimeSpan MaximumCodeLifetime = TimeSpan.FromMinutes(10);

    /// <summary>How long a code works, counted from the request (a late delivery gets a shorter validity).</summary>
    public TimeSpan CodeLifetime { get; set; } = MaximumCodeLifetime;

    /// <summary>Guesses per code; the code is dead after that, even when it is still inside its lifetime.</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>A request younger than this after the previous code is dropped silently (the answer stays the same).</summary>
    public TimeSpan ResendCooldown { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Codes sent to one account within <see cref="SendWindow"/>.</summary>
    public int MaxSendsPerWindow { get; set; } = 10;

    public TimeSpan SendWindow { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Codes sent to one account within <see cref="SendDayWindow"/>: a slow flood stays under the hourly limit.</summary>
    public int MaxSendsPerDay { get; set; } = 30;

    public TimeSpan SendDayWindow { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Registration with a code from the mailbox (plan "code = sign in or sign up"). Off until the proofs and the acceptance:
    /// while off, an unknown address behaves exactly as before.
    /// </summary>
    public bool SignUpEnabled { get; set; }

    /// <summary>Registration with a link from the mailbox: a separate switch from <see cref="SignUpEnabled"/>, off by default.</summary>
    public bool SignUpLinkEnabled { get; set; }
}
