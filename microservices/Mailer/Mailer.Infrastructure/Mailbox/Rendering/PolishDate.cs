using System.Globalization;

namespace Mailer.Infrastructure.Mailbox.Rendering;

internal static class PolishDate
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");

    /// <summary>UTC time shown in Polish time: "5 grudnia 2026, 14:03".</summary>
    public static string Format(DateTime utc) => Format(utc, Polish);

    /// <summary>Polish time (the app's time zone) written in another language, e.g. "5 December 2026, 14:03".</summary>
    public static string Format(DateTime utc, CultureInfo culture)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Warsaw);
        return local.ToString("d MMMM yyyy, HH:mm", culture);
    }

    /// <summary>Abbreviation of the Polish time at that instant: <c>CET</c> in winter, <c>CEST</c> in summer.</summary>
    public static string ZoneAbbreviation(DateTime utc)
    {
        var instant = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return Warsaw.IsDaylightSavingTime(instant) ? "CEST" : "CET";
    }
}
