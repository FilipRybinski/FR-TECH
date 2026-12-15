using Identity.Core.Dictionary;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Preferences;

namespace Identity.Application.Mapping;

public static class IdentityMapping
{
    /// <summary>
    /// <see cref="_Identity.Preferences"/> and <see cref="_Identity.DeniedModules"/> must be loaded; missing preferences are
    /// shown as the defaults. <paramref name="roleName"/> is used when <see cref="_Identity.Role"/> is not loaded (a new user).
    /// </summary>
    public static IdentityDto ToDto(this _Identity identity, string? roleName = null) =>
        new(identity.Id, identity.Email, identity.Preferences.ToDto(),
            identity.Role?.Name ?? roleName ?? UserRoleDictionary.User,
            identity.DeniedModules.Select(m => m.Module).Order(StringComparer.Ordinal).ToList(),
            identity.GoogleSubject is not null,
            identity.HasPassword,
            identity.IsTwoFactorEnabled);

    public static PreferencesDto ToDto(this UserPreferences? preferences) =>
        preferences is null
            ? DefaultPreferences
            : new(PreferenceValues.ToValue(preferences.Theme), PreferenceValues.ToValue(preferences.Language), preferences.EmailNotifications,
                PreferenceValues.ToValue(preferences.TextScale));

    private static readonly PreferencesDto DefaultPreferences = new(
        PreferenceValues.ToValue(UserPreferences.DefaultTheme),
        PreferenceValues.ToValue(UserPreferences.DefaultLanguage),
        UserPreferences.DefaultEmailNotifications,
        PreferenceValues.ToValue(UserPreferences.DefaultTextScale));
}
