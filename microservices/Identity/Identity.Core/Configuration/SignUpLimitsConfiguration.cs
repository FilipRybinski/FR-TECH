namespace Identity.Core.Configuration;

/// <summary>
/// Section <c>SignUpLimitsConfiguration</c>: daily limits of the registration flow. All values have defaults.
/// The windows are fixed UTC days, so a day change resets every counter.
/// </summary>
public sealed class SignUpLimitsConfiguration
{
    /// <summary>Codes or links requested for one address per day.</summary>
    public int PerAddressPerDay { get; set; } = 10;

    /// <summary>"Account exists" notices sent to one address per day.</summary>
    public int ExistsNoticesPerAddressPerDay { get; set; } = 3;

    /// <summary>Requests from one client address per day.</summary>
    public int PerIpPerDay { get; set; } = 20;

    /// <summary>Registration mails of the whole service per day.</summary>
    public int GlobalPerDay { get; set; } = 300;

    /// <summary>Password-reset notices for addresses without an account (shared flow) per day.</summary>
    public int ResetNoticesPerAddressPerDay { get; set; } = 10;

    /// <summary>Completed activations per client address and per day.</summary>
    public int ActivationsPerIpPerDay { get; set; } = 10;

    public int ActivationsGlobalPerDay { get; set; } = 200;

    /// <summary>A new request for the same address inside this time keeps the earlier ticket.</summary>
    public TimeSpan Cooldown { get; set; } = TimeSpan.FromSeconds(60);

    public TimeSpan TicketLifetime { get; set; } = TimeSpan.FromMinutes(10);

    public int MaxCodeAttempts { get; set; } = 5;
}
