namespace Identity.Core.Configuration;

/// <summary>
/// Section <c>TwoFactorConfiguration</c> (docs/archive/ACCOUNT-SETTINGS.md D-U5, D-U8). All values have defaults, so the section
/// is optional.
/// </summary>
public sealed class TwoFactorConfiguration
{
    /// <summary>Name shown in the authenticator app.</summary>
    public string Issuer { get; set; } = "FR-TECH";

    /// <summary>How long the second step of a sign-in may take.</summary>
    public TimeSpan ChallengeLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How long the setup wizard may take between "Dalej" and the first code.</summary>
    public TimeSpan SetupLifetime { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>How long "Aktywuj konto" works after signing in to a deactivated account.</summary>
    public TimeSpan ReactivationLifetime { get; set; } = TimeSpan.FromMinutes(5);
}
