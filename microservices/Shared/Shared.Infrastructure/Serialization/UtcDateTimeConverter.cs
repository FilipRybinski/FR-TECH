using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shared.Infrastructure.Serialization;

/// <summary>
/// Every time is stored in UTC (<c>timestamp without time zone</c>), but Npgsql reads it back as
/// <see cref="DateTimeKind.Unspecified"/>, which would be written without a zone and read by browsers as local time.
/// Writes such values with <c>Z</c>; a value with an explicit zone is converted to UTC when read.
/// </summary>
public sealed class UtcDateTimeConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetDateTime();
        return value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value;
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Kind switch
        {
            DateTimeKind.Local => value.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            _ => value,
        });
}
