namespace Identity.Core.DTO;

/// <summary>The signed-in user (SignUp, SignIn, IsAuthorized).</summary>
/// <param name="Role"><c>User</c> or <c>Administrator</c>.</param>
/// <param name="DeniedModules">Module keys the user may not open (e.g. <c>dashboard</c>); empty for most users.</param>
/// <param name="GoogleLinked">A Google account is connected (sign-in with Google works; Preferences shows it instead of "Connect").</param>
public sealed record IdentityDto(
    Guid Id,
    string Email,
    string Name,
    string Surname,
    PreferencesDto Preferences,
    string Role,
    IReadOnlyList<string> DeniedModules,
    bool GoogleLinked);
