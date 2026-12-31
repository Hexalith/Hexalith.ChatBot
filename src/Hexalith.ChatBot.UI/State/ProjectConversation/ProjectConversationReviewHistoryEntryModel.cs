namespace Hexalith.ChatBot.UI.State.ProjectConversation;

public sealed record ProjectConversationReviewHistoryEntryModel(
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
    string ReasonCode,
    string? State = null,
    bool? IsTerminal = null,
    string? SafeNextAction = null,
    string? DecisionSlotId = null,
    string? PredecessorId = null,
    string? SuccessorId = null,
    string? PolicyReference = null,
    IReadOnlyList<string>? EvidenceReferences = null,
    string? Rationale = null);
