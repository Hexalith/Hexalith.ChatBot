using System.Text.Json;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>Reads the closed kebab-case disposition reason contract without changing legacy event encoding.</summary>
public sealed class ParticipantDispositionReasonJsonConverter()
    : JsonStringEnumConverter<ParticipantResolutionBlockedReason>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false);
