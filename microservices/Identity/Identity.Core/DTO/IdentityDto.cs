using Identity.Core.Dictionary;
using System.ComponentModel.DataAnnotations;
namespace Identity.Core.DTO;

/// <summary>The signed-in user (SignUp, SignIn, IsAuthorized).</summary>
/// <param name="Role"><c>User</c> or <c>Administrator</c>.</param>
/// <param name="DeniedModules">Module keys the user may not open (e.g. <c>dashboard</c>); empty for most users.</param>
/// <param name="GoogleLinked">A Google account is connected (sign-in with Google works; the settings show it instead of "Connect").</param>
/// <param name="HasPassword">False for accounts created with Google until they set a password (docs/ARCHITECTURE.md § 3.2 D-U1).</param>
/// <param name="TwoFactorEnabled">Two-step verification is on (D-U5).</param>
/// <param name="IsNewAccount">True only in the answer of the sign-in with a code that created (or took over) the account; false everywhere else.</param>
public sealed record IdentityDto(
    Guid Id,
    string Email,
    PreferencesDto Preferences,
    [property: AllowedValues(UserRoleDictionary.User, UserRoleDictionary.Administrator)] string Role,
    IReadOnlyList<string> DeniedModules,
    bool GoogleLinked,
    bool HasPassword = true,
    bool TwoFactorEnabled = false,
    bool IsNewAccount = false);
