using System.Text.Json;

using Hexalith.ChatBot.Server.Gateway;
using Hexalith.EventStore.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>
/// Treats every envelope as integrity-marked, so tests can reach commit revalidation with payload bytes that no real
/// marker could bind (for example empty or unparseable payloads).
/// </summary>
internal sealed class AcceptingAdmissionMarker : IChatBotAdmissionMarker
{
    /// <inheritdoc />
    public string Create(string messageId, string tenantId, string aggregateId, string commandType, JsonElement payload,
        string correlationId, string actorId, string surfaceOrigin, string? taskId)
        => "synthetic-accepting-marker";

    /// <inheritdoc />
    public bool IsValid(CommandEnvelope command) => true;
}
