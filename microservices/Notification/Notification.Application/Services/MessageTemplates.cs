using System.Globalization;
using System.Text.RegularExpressions;
using Notification.Core.Entities;
using Notification.Core.Resources;
using Shared.Core.Localization;

namespace Notification.Application.Services;

/// <summary>
/// Texts that other services send as a key plus parameters (<c>SendUserNotification.MessageKey</c>) and that are written here,
/// in the language of the recipient's account, when the message is received. Keys are the resource names without the
/// <c>Msg_</c> prefix and the <c>_Title</c> / <c>_Text</c> suffix, dots and dashes written as underscores:
/// <c>photodrop.new-photos</c> is <c>Msg_photodrop_new_photos_Title</c>. A text with a <c>count</c> parameter may have the forms
/// <c>_Text_one</c>, <c>_Text_few</c>, <c>_Text_many</c>, <c>_Text_other</c> (CLDR categories) next to the plain <c>_Text</c>.
/// </summary>
public static partial class MessageTemplates
{
    /// <returns>The title and the text, or null when the key is not known: the caller keeps the text of the sender.</returns>
    public static (string Title, string Text)? TryRender(string key, IReadOnlyDictionary<string, string>? parameters, string? language)
    {
        var culture = CultureInfo.GetCultureInfo(SupportedLanguages.Normalize(language));
        var resource = "Msg_" + NonName().Replace(key, "_");
        var title = NotificationMessages.ResourceManager.GetString(resource + "_Title", culture);
        var text = TextFor(resource, parameters, culture);
        if (title is null || text is null)
        {
            return null;
        }

        return (Fill(title, parameters), Truncate(Fill(text, parameters), NotificationItem.TextMaxLength));
    }

    private static string? TextFor(string resource, IReadOnlyDictionary<string, string>? parameters, CultureInfo culture)
    {
        if (parameters is not null && parameters.TryGetValue("count", out var raw)
            && long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            && NotificationMessages.ResourceManager.GetString($"{resource}_Text_{Category(culture.TwoLetterISOLanguageName, count)}", culture)
                is { } plural)
        {
            return plural;
        }

        return NotificationMessages.ResourceManager.GetString(resource + "_Text", culture)
               ?? NotificationMessages.ResourceManager.GetString(resource + "_Text_other", culture);
    }

    /// <summary>CLDR plural category of a whole number: Polish has one, few and many, English one and other.</summary>
    internal static string Category(string language, long count)
    {
        if (language != "pl")
        {
            return count == 1 ? "one" : "other";
        }

        if (count == 1)
        {
            return "one";
        }

        return count % 10 is >= 2 and <= 4 && count % 100 is not (>= 12 and <= 14) ? "few" : "many";
    }

    /// <summary>Placeholders are replaced once, so a value that looks like a placeholder stays as it is (plain text, never markup).</summary>
    private static string Fill(string template, IReadOnlyDictionary<string, string>? parameters) =>
        Placeholder().Replace(template, match =>
            parameters is not null && parameters.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value);

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"[^A-Za-z0-9]")]
    private static partial Regex NonName();
}
