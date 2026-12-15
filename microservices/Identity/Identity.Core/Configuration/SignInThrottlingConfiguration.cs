namespace Identity.Core.Configuration;

/// <summary>Section <c>SignInThrottlingConfiguration</c> of Identity's appsettings (docs/ARCHITECTURE.md § 3.1, D-S3).</summary>
public sealed class SignInThrottlingConfiguration
{
    /// <summary>This many failed checks against one counter within <see cref="FailureWindow"/> lock it.</summary>
    public int MaxFailedAttempts { get; set; } = 5;

    public TimeSpan FailureWindow { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How long checks against a locked counter are refused (429 <c>TOO_MANY_ATTEMPTS</c>).</summary>
    public TimeSpan LockoutDuration { get; set; } = TimeSpan.FromMinutes(5);
}
