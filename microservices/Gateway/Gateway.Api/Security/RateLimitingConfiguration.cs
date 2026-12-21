namespace Gateway.Api.Security;

/// <summary>Per-IP limits of the Gateway; the section is optional, these defaults apply without it.</summary>
public sealed class RateLimitingConfiguration
{
    public bool Enabled { get; set; } = true;

    /// <summary>Sustained requests per minute from one IP (all API paths except open WebSockets).</summary>
    public int RequestsPerIpPerMinute { get; set; } = 1200;

    /// <summary>Requests one IP may send at once before the sustained rate applies (page start, parallel chunks).</summary>
    public int BurstPerIp { get; set; } = 300;

    /// <summary>
    /// POST path -> requests per IP per hour, on top of the per-minute limit. A request for a sign-in code sends an e-mail
    /// (to an existing account or to a new address), so one client may ask for 30 codes an hour at most.
    /// Per Gateway instance; the hard ceiling of the e-mails sent is in Identity.
    /// </summary>
    public Dictionary<string, int> AccountPerIpPerHour { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["/Identity/SignIn/Code/Request"] = 30,
        ["/Identity/TwoFactor/DisableRequest/Link"] = 10,
    };

    /// <summary>POST path (or "METHOD path") → requests per IP per minute, for the anonymous account endpoints and the account settings.</summary>
    public Dictionary<string, int> AccountPerIpPerMinute { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["/Identity/SignIn"] = 20,
        // Sign-in with a code from the e-mail: asking sends an e-mail, guessing is also limited per code and per address.
        ["/Identity/SignIn/Code/Request"] = 5,
        ["/Identity/SignIn/Code"] = 20,
        ["/Identity/SignUp"] = 5,
        ["/Identity/ForgotPassword"] = 5,
        ["/Identity/ResetPassword"] = 10,
        ["/Identity/ResetPassword/Check"] = 20,
        ["/Identity/SignUp/Complete"] = 10,
        ["/Identity/Unsubscribe"] = 10,

        // Account settings (docs/ARCHITECTURE.md § 3.2); wrong passwords and codes also count toward the sign-in lockout.
        ["/Identity/SignIn/TwoFactor"] = 20,
        ["/Identity/ChangePassword"] = 10,
        ["/Identity/RequestEmailChange"] = 10,
        ["/Identity/TwoFactor/Setup"] = 10,
        ["/Identity/TwoFactor/Enable"] = 10,
        ["/Identity/TwoFactor/Disable"] = 10,
        ["/Identity/TwoFactor/RecoveryCodes"] = 10,
        // D1 (anonymous): asking sends an e-mail; the second call checks a password.
        ["/Identity/TwoFactor/DisableRequest/Link"] = 5,
        ["/Identity/TwoFactor/DisableRequest"] = 10,
        ["/Identity/TwoFactor/DisableRequest/NotMe"] = 10,
        ["/Identity/TwoFactor/DisableRequest/NotMe/Check"] = 20,
        ["/Identity/Google/Unlink"] = 10,
        // "Potwierdź, że to Ty": a wrong password or code counts toward the lockout too; asking for a code sends an e-mail.
        ["/Identity/Reauth/Password"] = 10,
        ["/Identity/Reauth/EmailCode/Request"] = 5,
        ["/Identity/Reauth/EmailCode"] = 10,
        ["/Identity/Reauth/TwoFactor"] = 10,
        ["/Identity/DeactivateAccount"] = 10,
        ["/Identity/DeleteAccount"] = 10,
        ["/Identity/SendSetPasswordLink"] = 5,
        ["/Identity/ResendEmailChange"] = 5,
        ["/Identity/ConfirmEmailChange"] = 10,
        ["/Identity/ConfirmAccountAction"] = 10,
        ["/Identity/ReactivateAccount"] = 10,

        // Dashboard layout: a key with a method ("PUT /path") limits that method only; reading the layout is not limited here.
        ["PUT /Identity/Dashboard"] = 60,
    };
}
