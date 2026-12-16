namespace Identity.Core.Entities;

/// <summary>
/// The two-step state a sign-in was decided on; checked again, under the account row lock, when its session is saved
/// (docs/ARCHITECTURE.md § 3.2 D-U5). <see cref="EnabledAt"/> is the version: null means it was off, and every activation
/// writes a new time, so a switch off and on again is noticed as well.
/// </summary>
public sealed record TwoFactorDecision
{
    private TwoFactorDecision(bool isChecked, DateTime? enabledAt)
    {
        IsChecked = isChecked;
        EnabledAt = enabledAt;
    }

    /// <summary>False only for <see cref="NotApplicable"/>: the state is not compared.</summary>
    public bool IsChecked { get; }

    public DateTime? EnabledAt { get; }

    /// <summary>Google sign-ins: Google protects them, so the two-step state does not matter (D-U5).</summary>
    public static TwoFactorDecision NotApplicable { get; } = new(false, null);

    /// <summary>The sign-in was decided while <c>TwoFactorEnabledAt</c> was <paramref name="enabledAt"/> (null = off).</summary>
    public static TwoFactorDecision On(DateTime? enabledAt) => new(true, enabledAt);
}
