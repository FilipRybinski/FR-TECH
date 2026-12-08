namespace Identity.Core.Configuration;

/// <summary>Frontend pages that e-mail links open; the token is appended as <c>?token=…</c>.</summary>
public sealed class AccountLinksConfiguration
{
    /// <summary>E.g. https://fr-tech.pl/confirm-email.</summary>
    public string ConfirmEmailUrl { get; set; } = string.Empty;

    /// <summary>E.g. https://fr-tech.pl/reset-password.</summary>
    public string ResetPasswordUrl { get; set; } = string.Empty;

    /// <summary>E.g. https://fr-tech.pl/unsubscribe: page that turns off e-mail notifications (link in notification e-mails).</summary>
    public string UnsubscribeUrl { get; set; } = string.Empty;

    /// <summary>E.g. https://fr-tech.pl/confirm-email-change: confirms a new address (docs/archive/ACCOUNT-SETTINGS.md D-U3).</summary>
    public string ConfirmEmailChangeUrl { get; set; } = string.Empty;

    /// <summary>E.g. https://fr-tech.pl/confirm-account-action: confirms deactivating or deleting an account without a password (D-U8).</summary>
    public string ConfirmAccountActionUrl { get; set; } = string.Empty;

    /// <summary>E.g. https://fr-tech.pl/forgot-password: "not you? reset your password" in security e-mails (D-U10).</summary>
    public string ForgotPasswordUrl { get; set; } = string.Empty;
}
