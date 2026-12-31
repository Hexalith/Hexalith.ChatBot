using System.Text.Json.Serialization;

namespace Hexalith.ChatBot.Contracts.Queries;

public sealed record ProjectConversationReviewHistoryEntry(
    string ReviewedResourceKind,
    string ReviewedResourceId,
    string ActionCode,
    string? DecisionCode,
    string? ActorKind,
    string? ActorLabel,
    DateTimeOffset ReviewedAtUtc,
    string? SurfaceOrigin,
    string? CorrelationId,
    string? OperationId,
    string RedactionState,
    string ReasonCode)
{
    /// <summary>Projected workflow state at the transition.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? State { get; init; }

    /// <summary>Whether this transition ends work for its subject.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsTerminal { get; init; }

    /// <summary>Permitted next step at the transition.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SafeNextAction { get; init; }

    /// <summary>Authoritative human decision slot, when recorded.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DecisionSlotId { get; init; }

    /// <summary>Earlier subject or operation superseded by this transition.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PredecessorId { get; init; }

    /// <summary>Successor subject or retry operation.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SuccessorId { get; init; }

    /// <summary>Permitted policy snapshot identifier.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PolicyReference { get; init; }

    /// <summary>Permitted evidence identifiers.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? EvidenceReferences { get; init; }

    /// <summary>Normalized authorized note text, populated only for this read.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Rationale { get; init; }
}
