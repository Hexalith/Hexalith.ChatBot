using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Hexalith.ChatBot.Server.Gateway.Idempotency;

internal static class CoarseIdempotencyCanonicalizer
{
    public static string HashCanonicalJson(JsonElement element, bool normalizePropertyNames = true, bool preserveTypedEncoding = false)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = false }))
        {
            WriteCanonicalJson(writer, element, normalizePropertyNames, preserveTypedEncoding);
        }

        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }

    public static string HashUtf8(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static void WriteCanonicalJson(Utf8JsonWriter writer, JsonElement element, bool normalizePropertyNames, bool preserveTypedEncoding)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                IEnumerable<JsonProperty> properties = element.EnumerateObject();
                if (!preserveTypedEncoding)
                {
                    properties = properties.OrderBy(property => CanonicalName(property.Name), StringComparer.Ordinal);
                }
                foreach (JsonProperty property in properties)
                {
                    writer.WritePropertyName(CanonicalName(property.Name));
                    WriteCanonicalJson(writer, property.Value, normalizePropertyNames, preserveTypedEncoding);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in element.EnumerateArray())
                {
                    WriteCanonicalJson(writer, item, normalizePropertyNames, preserveTypedEncoding);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                string original = element.GetString()!;
                string normalized = original.Normalize(NormalizationForm.FormC);
                if (preserveTypedEncoding && original == normalized)
                {
                    // DateTimeOffset writes a literal UTC offset. Re-encoding it as a string
                    // would escape the plus sign and change already persisted receipts.
                    writer.WriteRawValue(element.GetRawText());
                }
                else
                {
                    writer.WriteStringValue(normalized);
                }
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(element.GetRawText());
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                writer.WriteNullValue();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(element), element.ValueKind, "Unsupported JSON value kind.");
        }
        string CanonicalName(string name) => normalizePropertyNames ? name.Normalize(NormalizationForm.FormC) : name;
    }
}
