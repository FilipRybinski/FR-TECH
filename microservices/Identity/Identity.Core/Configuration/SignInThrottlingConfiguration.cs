namespace Identity.Core.Configuration;

/// <summary>Section <c>SignInThrottlingConfiguration</c> of Identity's appsettings (docs/archive/CLEANUP-AND-SESSION.md § 4.6, D-S3).</summary>
public sealed class SignInThrottlingConfiguration
{
    /// <summary>This many failed sign-ins for one e-mail address within <see cref="FailureWindow"/> lock it.</summary>
    public int MaxFailedAttempts { get; set; } = 5;

    public TimeSpan FailureWindow { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How long sign-in for the address is refused (429 <c>TOO_MANY_ATTEMPTS</c>).</summary>
    public TimeSpan LockoutDuration { get; set; } = TimeSpan.FromMinutes(5);
}
