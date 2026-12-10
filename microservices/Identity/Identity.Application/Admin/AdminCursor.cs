using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Identity.Core.Exceptions;

namespace Identity.Application.Admin;

/// <summary>Opaque keyset cursor "time:id" (newest first), for the user list and the audit.</summary>
public static class AdminCursor
{
    public static string Encode(DateTime at, Guid id) =>
        Base64Url.EncodeToString(Encoding.ASCII.GetBytes($"{at.Ticks.ToString(CultureInfo.InvariantCulture)}:{id:N}"));

    public static (DateTime At, Guid Id)? Decode(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return null;
        }

        try
        {
            var parts = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(cursor)).Split(':');
            if (parts.Length == 2
                && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                && ticks > 0 && ticks <= DateTime.MaxValue.Ticks
                && Guid.TryParseExact(parts[1], "N", out var id))
            {
                return (new DateTime(ticks, DateTimeKind.Utc), id);
            }
        }
        catch (FormatException)
        {
        }

        throw new InvalidAdminCursorException();
    }

    /// <summary>Page size: <paramref name="limit"/> within 1..<paramref name="max"/>, <paramref name="fallback"/> when missing.</summary>
    public static int Limit(int? limit, int fallback, int max) => Math.Clamp(limit ?? fallback, 1, max);
}
