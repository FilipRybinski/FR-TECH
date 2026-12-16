namespace Identity.Core.Configuration;

/// <summary>Frontend pages that e-mail links open; the token is appended as <c>?token=…</c>.</summary>
public sealed class AccountLinksConfiguration
{
    /// <summary>App page for sign-up links, which carry their token in a fragment.</summary>
    public string CompleteSignUpUrl { get; set; } = string.Empty;

    /// <summary>Ordinary sign-in page for the existing-account notice.</summary>
    public string SignInUrl { get; set; } = string.Empty;

    /// <summary>E.g. https://fr-tech.pl/reset-password.</summary>
    public string ResetPasswordUrl { get; set; } = string.Empty;

    /// <summary>E.g. https://fr-tech.pl/unsubscribe: page that turns off e-mail notifications (link in notification e-mails).</summary>
    public string UnsubscribeUrl { get; set; } = string.Empty;

    /// <summary>E.g. https://fr-tech.pl/confirm-email-change: confirms a new address (docs/ARCHITECTURE.md § 3.2 D-U3).</summary>
    public string ConfirmEmailChangeUrl { get; set; } = string.Empty;

    /// <summary>E.g. https://fr-tech.pl/confirm-account-action: confirms deactivating or deleting an account without a password (D-U8).</summary>
    public string ConfirmAccountActionUrl { get; set; } = string.Empty;

    /// <summary>
    /// E.g. https://fr-tech.pl/forgot-password: "not you? reset your password" in security e-mails (D-U10). Required and
    /// checked at startup like <see cref="SessionsUrl"/>: on the address of <see cref="ResetPasswordUrl"/>, path <c>/forgot-password</c>.
    /// </summary>
    public string ForgotPasswordUrl { get; set; } = string.Empty;

    /// <summary>
    /// E.g. https://fr-tech.pl/app/settings/security: the list of sessions, linked from the "new sign-in" e-mail (D-U10).
    /// Required and checked at startup (<c>AccountLinksValidator</c>): an absolute https URL (http only on a loopback
    /// host) on the address of <see cref="ResetPasswordUrl"/>, path <c>/app/settings/security</c>, no query or fragment,
    /// so the alert never goes out without a working link and never with a foreign one.
    /// </summary>
    public string SessionsUrl { get; set; } = string.Empty;

    /// <summary>
    /// E.g. https://fr-tech.pl/disable-two-factor (D1): the page the one-time mailbox link opens. The token is in the fragment
    /// (<c>#token=�</c>). Optional; checked when set (<c>AccountLinksValidator</c>), and the link is not issued while it is empty.
    /// </summary>
    public string DisableTwoFactorUrl { get; set; } = string.Empty;

    /// <summary>E.g. https://fr-tech.pl/not-me (D1): the "To nie ja" page; the token is in the fragment. Optional like <see cref="DisableTwoFactorUrl"/>.</summary>
    public string NotMeUrl { get; set; } = string.Empty;
}
