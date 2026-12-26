using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ValorantTournament.API.Json
{
    // The database stores datetime2 with no offset, so EF hands back DateTimeKind.Unspecified.
    // Written as-is, the browser reads that as local time, which shifts every time and date.
    // Everything we store is UTC, so these write it with a Z and read incoming values as UTC.
    public class UtcDateTimeConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            DateTime value;
            try
            {
                value = reader.GetDateTime();
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException)
            {
                // A malformed date in the request body is the caller's
                // error (400), not a server fault (500).
                throw new JsonException("The value is not a valid date.", ex);
            }
            return value.Kind == DateTimeKind.Local
                ? value.ToUniversalTime()
                : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        {
            var utc = value.Kind == DateTimeKind.Utc
                ? value
                : value.Kind == DateTimeKind.Local
                    ? value.ToUniversalTime()
                    : DateTime.SpecifyKind(value, DateTimeKind.Utc);

            writer.WriteStringValue(utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
        }
    }

    public class NullableUtcDateTimeConverter : JsonConverter<DateTime?>
    {
        private static readonly UtcDateTimeConverter Inner = new UtcDateTimeConverter();

        public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.TokenType == JsonTokenType.Null
                ? null
                : Inner.Read(ref reader, typeof(DateTime), options);
        }

        public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }

            Inner.Write(writer, value.Value, options);
        }
    }
}