using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway.Idempotency;

namespace Hexalith.ChatBot.Server.Gateway.Receipts;

/// <summary>Computes canonical request equivalence without retaining or returning the payload.</summary>
internal static class ChatBotReceiptFingerprint
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    /// <summary>Includes the original expected revision, immutable origin and semantic input, not transport correlation or task IDs.</summary>
    internal static string Create(ChatBotGatewayContext context)
    {
        JsonElement payload = context.Submission.Request.Command is JsonElement json
            ? json
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, Options);
        string? commandType = context.Submission.Request.CommandType;
        Type? contract = typeof(IChatBotCommand).Assembly.GetType($"Hexalith.ChatBot.Contracts.Commands.{commandType}");
        if (payload.ValueKind != JsonValueKind.Object || contract is null || !typeof(IChatBotCommand).IsAssignableFrom(contract))
        {
            throw new JsonException("Unsupported receipt input.");
        }

        RequireUnambiguousNames(payload, contract);
        object? normalized = payload.Deserialize(contract, Options);
        if (normalized is CorrectEmailProjectAssociation)
        {
            normalized = Association.AssociationDecisionInput.Parse(nameof(CorrectEmailProjectAssociation), payload).Command;
        }
        JsonElement identity = JsonSerializer.SerializeToElement(new
        {
            Version = 1,
            context.TenantBinding.TenantId,
            context.Actor.ActorId,
            context.Actor.ActorType,
            context.Actor.ServiceClientId,
            context.Submission.Origin,
            CommandId = Association.AssociationDecisionInput.Supports(commandType)
                ? Association.AssociationDecisionInput.From((IChatBotCommand)normalized!).Slot
                : context.Submission.Request.CommandId,
            CommandType = commandType,
            context.Submission.Request.Concurrency,
            Authority = (context.Actor.Principal as ChatBotAuthorityPrincipal)?.ReceiptAuthorityEvidence
                .OrderBy(static evidence => evidence.Request.Owner, StringComparer.Ordinal)
                .ThenBy(static evidence => evidence.Request.Authority, StringComparer.Ordinal)
                .ThenBy(static evidence => evidence.Request.ResourceId, StringComparer.Ordinal)
                .ThenBy(static evidence => evidence.EvidenceId, StringComparer.Ordinal)
                .ThenBy(static evidence => evidence.Version, StringComparer.Ordinal)
                .Select(static evidence => new { evidence.Request, evidence.EvidenceId, evidence.Version })
                .ToArray(),
            // The typed command includes all contract-declared policy and approval references and payload revisions.
            Payload = JsonSerializer.SerializeToElement(normalized, contract, Options),
        }, Options);

        // Contract members have known names after binding. Dictionary keys are still ordinal user data.
        return CoarseIdempotencyCanonicalizer.HashCanonicalJson(identity, normalizePropertyNames: false);
    }

    private static void RequireUnambiguousNames(JsonElement element, Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (element.ValueKind == JsonValueKind.Object)
        {
            Type? dictionary = type.GetInterfaces().Prepend(type).FirstOrDefault(candidate =>
                candidate.IsGenericType && (candidate.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>) ||
                    candidate.GetGenericTypeDefinition() == typeof(IDictionary<,>)) && candidate.GetGenericArguments()[0] == typeof(string));
            Type? dictionaryValue = dictionary?.GetGenericArguments()[1];
            HashSet<string> names = new(dictionaryValue is null ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            IList<JsonPropertyInfo>? properties = null;
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!names.Add(dictionaryValue is null ? property.Name.Normalize() : property.Name))
                {
                    throw new JsonException("Ambiguous receipt input.");
                }

                Type childType = dictionaryValue ??
                    (properties ??= Options.GetTypeInfo(type).Properties).FirstOrDefault(member =>
                        string.Equals(member.Name, property.Name, StringComparison.OrdinalIgnoreCase))?.PropertyType ?? typeof(object);
                RequireUnambiguousNames(property.Value, childType);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            Type itemType = type.GetInterfaces().Prepend(type).FirstOrDefault(candidate =>
                candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0] ?? typeof(object);
            foreach (JsonElement item in element.EnumerateArray())
            {
                RequireUnambiguousNames(item, itemType);
            }
        }
    }
}
