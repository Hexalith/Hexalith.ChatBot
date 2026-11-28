using System.Text.Json;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Serialization;

/// <summary>
/// Writes <see cref="ChatBotSurfaceOrigin"/> as its stable wire token and reads that token, while still reading the
/// defined numeric ordinals that EventStore's legacy payload writer persisted for stored grant events.
/// </summary>
internal sealed class ChatBotSurfaceOriginJsonConverter : JsonConverter<ChatBotSurfaceOrigin>
{
    private static readonly JsonEnumMemberStringConverter<ChatBotSurfaceOrigin> WireConverter = new();

    /// <inheritdoc/>
    public override ChatBotSurfaceOrigin Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number)
        {
            return WireConverter.Read(ref reader, typeToConvert, options);
        }

        // At-rest compatibility only: an undefined ordinal is never mapped to a surface.
        return reader.TryGetInt32(out int ordinal) && Enum.IsDefined((ChatBotSurfaceOrigin)ordinal)
            ? (ChatBotSurfaceOrigin)ordinal
            : throw new JsonException($"Unknown {nameof(ChatBotSurfaceOrigin)} ordinal.");
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ChatBotSurfaceOrigin value, JsonSerializerOptions options)
        => WireConverter.Write(writer, value, options);

    /// <inheritdoc/>
    public override ChatBotSurfaceOrigin ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => WireConverter.ReadAsPropertyName(ref reader, typeToConvert, options);

    /// <inheritdoc/>
    public override void WriteAsPropertyName(Utf8JsonWriter writer, ChatBotSurfaceOrigin value, JsonSerializerOptions options)
        => WireConverter.WriteAsPropertyName(writer, value, options);
}
