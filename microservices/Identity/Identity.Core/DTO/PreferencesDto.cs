using System.ComponentModel.DataAnnotations;
namespace Identity.Core.DTO;

/// <param name="Theme"><c>light</c>, <c>dark</c> or <c>system</c>.</param>
/// <param name="Language"><c>pl</c> or <c>en</c>.</param>
/// <param name="EmailNotifications">Whether the user wants e-mails about new notifications.</param>
/// <param name="TextScale"><c>sm</c>, <c>md</c>, <c>lg</c> or <c>xl</c> (90, 100, 112.5, 125 %).</param>
public sealed record PreferencesDto(
    [property: AllowedValues("light", "dark", "system")] string Theme,
    [property: AllowedValues("pl", "en")] string Language,
    bool EmailNotifications,
    [property: AllowedValues("sm", "md", "lg", "xl")] string TextScale);
