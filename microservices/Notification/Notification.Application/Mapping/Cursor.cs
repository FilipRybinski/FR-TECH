using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Notification.Core.DTO;
using Notification.Core.Exceptions;

namespace Notification.Application.Mapping;

/// <summary>
/// Opaque page cursor: the creation time and id of the last item of the previous page (the id breaks ties between
/// items created at the same time). A cursor with the time only (made before the id was added) is still accepted.
/// </summary>
public static class Cursor
{
    public static string Encode(DateTime createdAt) =>
        Base64Url.EncodeToString(Encoding.ASCII.GetBytes(createdAt.Ticks.ToString(CultureInfo.InvariantCulture)));

    public static string Encode(DateTime createdAt, Guid id) =>
        Base64Url.EncodeToString(Encoding.ASCII.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{createdAt.Ticks}-{id:N}")));

    public static NotificationCursor? Decode(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return null;
        }

        try
        {
            var text = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(cursor));
            var separator = text.IndexOf('-');
            var ticksText = separator < 0 ? text : text[..separator];
            if (long.TryParse(ticksText, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                && ticks > 0 && ticks <= DateTime.MaxValue.Ticks)
            {
                var createdAt = new DateTime(ticks, DateTimeKind.Utc);
                if (separator < 0)
                {
                    return new NotificationCursor(createdAt);
                }

                if (Guid.TryParseExact(text[(separator + 1)..], "N", out var id))
                {
                    return new NotificationCursor(createdAt, id);
                }
            }
        }
        catch (FormatException)
        {
        }

        throw new InvalidCursorException();
    }
}
