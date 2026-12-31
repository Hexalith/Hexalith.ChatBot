using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>
/// Immutable metadata-only summary of an original association decision preserved across later human decisions or corrections.
/// </summary>
/// <param name="Outcome">Original scoring or disposition outcome.</param>
/// <param name="ThresholdBand">Original threshold band.</param>
/// <param name="ConfidenceScore">Original confidence score.</param>
/// <param name="ThresholdPolicyVersion">Exact threshold policy version used for the original decision.</param>
/// <param name="KernelVersion">Exact scorer/kernel version used for the original decision.</param>
/// <param name="DecidedAt">UTC timestamp when the original decision was recorded.</param>
/// <param name="RedactionState">Redaction posture of the preserved summary.</param>
/// <param name="ReasonCodes">Original typed reason codes.</param>
/// <param name="DecisionKind">Original decision kind, when recorded.</param>
/// <param name="ActorId">Original decision actor identifier, omitted when unauthorized or redacted.</param>
/// <param name="ActorType">Original decision actor type, omitted when unauthorized or redacted.</param>
/// <param name="DecisionEnvelopeId">Immutable original decision envelope identifier, when recorded.</param>
/// <param name="ProjectId">Authorized original Project identifier, omitted when the viewer lacks authority for that Project.</param>
public sealed record AssociationDecisionSummary(
    AssociationScoringOutcome Outcome,
    AssociationThresholdBand ThresholdBand,
    double ConfidenceScore,
    string ThresholdPolicyVersion,
    string KernelVersion,
    DateTimeOffset DecidedAt,
    string RedactionState,
    IReadOnlyList<AssociationReasonCode> ReasonCodes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AssociationDecisionKind? DecisionKind = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActorId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActorType = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DecisionEnvelopeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProjectId = null);
