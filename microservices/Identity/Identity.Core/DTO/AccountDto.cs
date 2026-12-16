using System.ComponentModel.DataAnnotations;
namespace Identity.Core.DTO;

/// <summary>
/// The signed-in user's account settings (<c>GET /Identity/Account</c>, docs/ARCHITECTURE.md § 3.2). Read only by the
/// settings screen, so the sign-in response stays small.
/// </summary>
/// <param name="EmailConfirmedAt">UTC; null for an account confirmed before the date was recorded.</param>
/// <param name="HasPassword">False for accounts created with Google until they set a password (D-U1).</param>
/// <param name="PendingEmail">New address waiting for confirmation (D-U3), or null.</param>
/// <param name="RecoveryCodesLeft">Unused recovery codes of two-step verification (0 when it is off).</param>
/// <param name="TwoFactorDisable">D1: the pending request to switch two-step verification off (the banner), or null.</param>
public sealed record AccountDto(
    Guid Id,
    string Email,
    DateTime CreatedAt,
    DateTime? EmailConfirmedAt,
    bool HasPassword,
    string? PendingEmail,
    bool TwoFactorEnabled,
    int RecoveryCodesLeft,
    AccountGoogleDto Google,
    TwoFactorDisablePendingDto? TwoFactorDisable = null);

/// <param name="Linked">A Google account is connected.</param>
/// <param name="Email">Address of the connected Google account, when known (accounts linked before it was recorded: null).</param>
public sealed record AccountGoogleDto(bool Linked, string? Email);

/// <summary>Answer of <c>TwoFactor/Setup</c>: what the QR code and the "enter the key" fallback show (D-U5).</summary>
/// <param name="Secret">Base32 key to type into the app by hand.</param>
/// <param name="OtpauthUri"><c>otpauth://totp/...</c>, drawn as the QR code by the frontend.</param>
public sealed record TwoFactorSetupDto(string Secret, string OtpauthUri);

/// <summary>Ten recovery codes <c>xxxx-xxxx</c>, shown once.</summary>
public sealed record RecoveryCodesDto(IReadOnlyList<string> RecoveryCodes);

/// <summary>
/// A sign-in that needs one more step, answered with 200 and without cookies (docs/ARCHITECTURE.md § 3.2):
/// <c>TWO_FACTOR_REQUIRED</c> with <paramref name="Challenge"/>, or <c>ACCOUNT_DEACTIVATED</c> /
/// <c>ACCOUNT_PENDING_DELETION</c> with <paramref name="Reactivation"/> (and <paramref name="DeletionAt"/>).
/// </summary>
public sealed record SignInStepDto(
    [property: AllowedValues(SignInStepDto.TwoFactorRequired, SignInStepDto.AccountDeactivated, SignInStepDto.AccountPendingDeletion)] string Code, string? Challenge = null, string? Reactivation = null, DateTime? DeletionAt = null)
{
    public const string TwoFactorRequired = "TWO_FACTOR_REQUIRED";
    public const string AccountDeactivated = "ACCOUNT_DEACTIVATED";
    public const string AccountPendingDeletion = "ACCOUNT_PENDING_DELETION";
}

/// <summary>Result of a sign-in step: the user (session started) or the next step.</summary>
public sealed record SignInOutcome(IdentityDto? User, SignInStepDto? Step);

/// <summary>Answer of <c>ConfirmEmailChange</c>.</summary>
public sealed record EmailChangedDto(string Email);

/// <summary>Answer of <c>ConfirmAccountAction</c> and <c>DeleteAccount</c>: <c>deactivate</c> or <c>delete</c>.</summary>
public sealed record AccountActionDto([property: AllowedValues("deactivate", "delete")] string Action, DateTime? DeletionAt = null);

/// <summary>Answer of <c>Sessions/RevokeOthers</c>.</summary>
public sealed record RevokedSessionsDto(int Revoked);
