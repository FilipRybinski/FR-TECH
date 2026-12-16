namespace Identity.Core.Configuration;

/// <summary>Section <c>AdministrationConfiguration</c> of Identity's appsettings.</summary>
public sealed class AdministrationConfiguration
{
    /// <summary>
    /// Accounts with these e-mail addresses are made administrators at start-up. The first administrator cannot be
    /// appointed from the panel, so this is how one comes to exist; removing an address later does not demote anybody.
    /// </summary>
    public string[] BootstrapAdministratorEmails { get; set; } = [];

    /// <summary>How long a deleted account can be restored before its data is removed for good (decision D3).</summary>
    public TimeSpan DeletedAccountRetention { get; set; } = TimeSpan.FromDays(30);

    /// <summary>How often deleted accounts past <see cref="DeletedAccountRetention"/> are looked for.</summary>
    public TimeSpan PurgeInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How often timed blocks that ran out are lifted (the guest pages of the account open again then).</summary>
    public TimeSpan ExpiredBlocksInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>"Last seen" is written at most this often per user, so <c>IsAuthorized</c> rarely writes.</summary>
    public TimeSpan LastSeenResolution { get; set; } = TimeSpan.FromMinutes(5);
}
