using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association;

public sealed record MailboxAssociationCandidatesGenerated(
    string AssociationId,
    string IntakeId,
    string TenantId,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    IReadOnlyList<AssociationCandidate> Candidates,
    IReadOnlyList<AssociationExclusion> Exclusions,
    LifecycleState LifecycleState,
    double ConfidenceScore,
    AssociationThresholdBand ThresholdBand,
    AssociationScoringOutcome Outcome,
    IReadOnlyList<AssociationReasonCode> ReasonCodes,
    string ThresholdPolicyVersion,
    string DerivationKernelVersion,
    DateTimeOffset DetectedAt,
    string RedactionState,
    string RetentionClass,
    long SourceVersion,
    string SchemaVersion,
    string CorrelationId,
    MailboxExternalSenderPosture? ExternalSender = null,
    MailboxAuthenticityStrictnessPolicySnapshot? StrictnessPolicy = null,
    string? RoutingReason = null,
    AssociationRoutingAudit? RoutingAudit = null,
    AssociationThresholdPolicySnapshot? Thresholds = null) : IEventPayload
{
    /// <summary>Inspectable M1 correction-derived learned-signal evaluations recorded during scoring.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AssociationLearnedSignalProvenance>? LearnedSignalEvaluations { get; init; }
}
