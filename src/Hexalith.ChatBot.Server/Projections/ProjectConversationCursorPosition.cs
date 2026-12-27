using System.Text.Json;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed record ProjectConversationCursorPosition(
    DateTimeOffset OccurredAt,
    string ItemId,
    DateTimeOffset? ExpiresAtUtc = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Default opaque cursor lifetime enforced on server reads.</summary>
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(15);

    public string ToProtectedPosition()
        => JsonSerializer.Serialize(
            new CursorPositionPayload(OccurredAt.UtcTicks, ItemId, ExpiresAtUtc?.ToUniversalTime().UtcTicks),
            JsonOptions);

    public string ToProtectedPosition(DateTimeOffset expiresAtUtc)
        => JsonSerializer.Serialize(
            new CursorPositionPayload(OccurredAt.UtcTicks, ItemId, expiresAtUtc.ToUniversalTime().UtcTicks),
            JsonOptions);

    public static bool TryParse(string? value, out ProjectConversationCursorPosition? position)
        => TryParseCore(value, nowUtc: null, out position);

    public static bool TryParse(string? value, DateTimeOffset nowUtc, out ProjectConversationCursorPosition? position)
        => TryParseCore(value, nowUtc.ToUniversalTime(), out position);

    private static bool TryParseCore(
        string? value,
        DateTimeOffset? nowUtc,
        out ProjectConversationCursorPosition? position)
    {
        position = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        try
        {
            CursorPositionPayload? payload = JsonSerializer.Deserialize<CursorPositionPayload>(value, JsonOptions);
            if (payload is null || string.IsNullOrWhiteSpace(payload.ItemId))
            {
                return false;
            }

            DateTimeOffset occurredAt = new(payload.OccurredAtUtcTicks, TimeSpan.Zero);
            DateTimeOffset? expiresAtUtc = payload.ExpiresAtUtcTicks is { } expiryTicks
                ? new DateTimeOffset(expiryTicks, TimeSpan.Zero)
                : null;

            if (nowUtc is { } currentUtc)
            {
                if (expiresAtUtc is null || currentUtc >= expiresAtUtc.Value)
                {
                    return false;
                }
            }

            position = new ProjectConversationCursorPosition(occurredAt, payload.ItemId, expiresAtUtc);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private sealed record CursorPositionPayload(long OccurredAtUtcTicks, string ItemId, long? ExpiresAtUtcTicks = null);
}
