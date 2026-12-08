using Identity.Core.Entities;

namespace Identity.Application.Security;

/// <summary>
/// Browser, system and device type from a User-Agent (D-U7). Good enough for "Chrome na Windows": the list helps the
/// user recognise their devices, it is not a security decision. Unknown values stay empty (the UI says "Nieznana").
/// </summary>
public static class UserAgentParser
{
    public static SessionClient Parse(string? userAgent)
    {
        var ua = userAgent ?? string.Empty;
        return new SessionClient(Browser(ua), Os(ua), Device(ua), string.IsNullOrWhiteSpace(userAgent) ? null : userAgent);
    }

    private static string Browser(string ua) =>
        Has(ua, "Edg/") || Has(ua, "EdgA/") || Has(ua, "EdgiOS/") ? "Edge"
        : Has(ua, "OPR/") || Has(ua, "Opera") ? "Opera"
        : Has(ua, "SamsungBrowser/") ? "Samsung Internet"
        : Has(ua, "Firefox/") || Has(ua, "FxiOS/") ? "Firefox"
        : Has(ua, "Chrome/") || Has(ua, "CriOS/") ? "Chrome"
        : Has(ua, "Safari/") && Has(ua, "Version/") ? "Safari"
        : string.Empty;

    private static string Os(string ua) =>
        Has(ua, "Windows") ? "Windows"
        : Has(ua, "iPhone") || Has(ua, "iPad") || Has(ua, "iPod") ? "iOS"
        : Has(ua, "Android") ? "Android"
        : Has(ua, "CrOS") ? "ChromeOS"
        : Has(ua, "Mac OS X") || Has(ua, "Macintosh") ? "macOS"
        : Has(ua, "Linux") ? "Linux"
        : string.Empty;

    private static SessionDevice Device(string ua) =>
        Has(ua, "iPad") || Has(ua, "Tablet") || (Has(ua, "Android") && !Has(ua, "Mobile")) ? SessionDevice.Tablet
        : Has(ua, "Mobi") || Has(ua, "iPhone") ? SessionDevice.Mobile
        : SessionDevice.Desktop;

    private static bool Has(string ua, string part) => ua.Contains(part, StringComparison.OrdinalIgnoreCase);
}
