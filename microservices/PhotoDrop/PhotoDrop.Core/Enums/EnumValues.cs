namespace PhotoDrop.Core.Enums;

/// <summary>
/// API and database text of the closed sets (lower case, as in the contract). Parsed at the edge, so the rest of the
/// code works with enums.
/// </summary>
public static class EnumValues
{
    public static string ToValue(this StorageProviderKey key) => key switch
    {
        StorageProviderKey.Google => "google",
        StorageProviderKey.Unavailable => "unavailable",
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

    public static bool TryParseProvider(string? value, out StorageProviderKey key)
    {
        switch (value)
        {
            case "google": key = StorageProviderKey.Google; return true;
            default: key = default; return false;
        }
    }

    public static StorageProviderKey ParseProvider(string value) =>
        TryParseProvider(value, out var key) ? key : throw new ArgumentOutOfRangeException(nameof(value), value, null);

    public static string ToValue(this EventStatus status) => status.ToString().ToLowerInvariant();
    public static string ToValue(this StorageStatus status) => status.ToString().ToLowerInvariant();
    /// <summary>Contract (HANDOFF): <c>none</c> | <c>optional</c> | <c>required</c>; <c>none</c> is stored as <c>Hidden</c>.</summary>
    public static string ToValue(this GuestNameMode mode) => mode switch
    {
        GuestNameMode.Optional => "optional",
        GuestNameMode.Required => "required",
        GuestNameMode.Hidden => "none",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    public static bool TryParseGuestNameMode(string? value, out GuestNameMode mode)
    {
        switch (value)
        {
            case "optional": mode = GuestNameMode.Optional; return true;
            case "required": mode = GuestNameMode.Required; return true;
            case "none": mode = GuestNameMode.Hidden; return true;
            default: mode = default; return false;
        }
    }

    public static GuestNameMode ParseGuestNameMode(string value) =>
        TryParseGuestNameMode(value, out var mode) ? mode : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    public static string ToValue(this UploadStatus status) => status.ToString().ToLowerInvariant();
    public static string ToValue(this UploadMode mode) => mode.ToString().ToLowerInvariant();

    public static TEnum Parse<TEnum>(string value) where TEnum : struct, Enum =>
        Enum.Parse<TEnum>(value, ignoreCase: true);

    public static bool TryParse<TEnum>(string? value, out TEnum result) where TEnum : struct, Enum
    {
        result = default;
        return value is not null && value.All(char.IsLower) && Enum.TryParse(value, ignoreCase: true, out result)
               && Enum.IsDefined(result);
    }
}
