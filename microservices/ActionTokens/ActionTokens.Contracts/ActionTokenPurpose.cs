using System.Text.Json.Serialization;

namespace ActionTokens.Contracts;

/// <summary>What a token allows. A token issued for one purpose is never accepted for another.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ActionTokenPurpose>))]
public enum ActionTokenPurpose
{
    EmailConfirmation = 1,
    PasswordReset = 2,

    /// <summary>Link in notification e-mails that turns e-mail notifications off; reusable and long-lived.</summary>
    Unsubscribe = 3,

    /// <summary>Confirms a new e-mail address from its mailbox (docs/archive/ACCOUNT-SETTINGS.md D-U3).</summary>
    EmailChange = 4,

    /// <summary>Confirms deactivating an account without a password (D-U8).</summary>
    AccountDeactivation = 5,

    /// <summary>Confirms deleting an account without a password (D-U8).</summary>
    AccountDeletion = 6,
}
