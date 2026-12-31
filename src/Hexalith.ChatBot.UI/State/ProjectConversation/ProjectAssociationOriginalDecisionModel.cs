namespace Hexalith.ChatBot.UI.State.ProjectConversation;

/// <summary>
/// Immutable original association decision summary preserved without overwrite when superseded by a later decision or correction.
/// </summary>
public sealed record ProjectAssociationOriginalDecisionModel(
    string Outcome,
    string ThresholdBand,
    double ConfidenceScore,
    string ThresholdPolicyVersion,
    string KernelVersion,
    DateTimeOffset DecidedAt,
    string RedactionState,
    IReadOnlyList<string> ReasonCodes,
    string? DecisionKind = null,
    string? ActorId = null,
    string? ActorType = null,
    string? DecisionEnvelopeId = null,
    string? ProjectId = null);
