using System.Collections.Concurrent;
using System.Globalization;
using System.Resources;
using Mailer.Infrastructure.Mailbox.Rendering;

namespace Mailer.Infrastructure.Mailbox.Resources;

/// <summary>
/// The texts of the account notice e-mails: <c>AccountNoticeMessages.resx</c> (English, the neutral resource) and
/// <c>AccountNoticeMessages.pl.resx</c> (Polish), the same mechanism as the other services use for their messages.
/// <para>
/// The lookup is strict on purpose. <see cref="ResourceManager.GetString(string)"/> quietly falls back to the English
/// text when a Polish one is missing, and returns null for a missing key: either would send a half-translated or an
/// empty e-mail. Here a missing set, key or value throws, so the message is retried and then lands in the error queue,
/// and a test fails the build first (docs/ARCHITECTURE.md § 3.2 D-U10).
/// </para>
/// </summary>
internal static class AccountNoticeMessages
{
    private static readonly ResourceManager Manager = new(
        "Mailer.Infrastructure.Mailbox.Resources.AccountNoticeMessages", typeof(AccountNoticeMessages).Assembly);

    private static readonly ConcurrentDictionary<EmailLanguage, ResourceSet> Sets = new();

    /// <summary>The text of <paramref name="key"/> in <paramref name="language"/>, with <c>{0}</c>… replaced by <paramref name="args"/>.</summary>
    public static string Get(EmailLanguage language, string key, params object?[] args)
    {
        var text = Set(language).GetString(key);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException($"E-mail text '{key}' is missing or empty in the {language} resources.");
        }

        return args.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, args);
    }

    /// <summary>All keys of one language (the tests compare the two languages).</summary>
    public static IReadOnlyDictionary<string, string?> All(EmailLanguage language)
    {
        var result = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in Set(language))
        {
            result[(string)entry.Key] = entry.Value as string;
        }

        return result;
    }

    // Only this language's own file: no fallback to the neutral (English) one for Polish.
    private static ResourceSet Set(EmailLanguage language) => Sets.GetOrAdd(language, static l =>
        Manager.GetResourceSet(l == EmailLanguage.Pl ? CultureInfo.GetCultureInfo("pl") : CultureInfo.InvariantCulture,
            createIfNotExists: true, tryParents: false)
        ?? throw new InvalidOperationException($"E-mail texts for {l} are not part of the assembly."));
}
