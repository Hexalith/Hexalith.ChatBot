using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>Returns a deferred item to review without selecting a Project.</summary>
/// <param name="AssociationId">Workflow consuming the decision slot.</param>
/// <param name="IntakeId">Immutable email capture identifier.</param>
/// <param name="TenantId">Tenant that owns the workflow.</param>
/// <param name="ActorId">Authenticated decision maker.</param>
/// <param name="ActorType">Verified actor class.</param>
/// <param name="SourceMailboxId">Original mailbox.</param>
/// <param name="SourceConversationId">Original conversation.</param>
/// <param name="SourceThreadId">Original thread when known.</param>
/// <param name="DecisionKind">Committed disposition.</param>
/// <param name="CandidateProjectIds">Empty because this transition selects no Project.</param>
/// <param name="EvidenceRefs">Authorized metadata references with protection boundaries.</param>
/// <param name="ConfidenceScore">Confidence at scoring time.</param>
/// <param name="ThresholdBand">Band under the captured threshold policy.</param>
/// <param name="ReasonCodes">Deterministic scoring reasons.</param>
/// <param name="ThresholdPolicyVersion">Version used to classify confidence.</param>
/// <param name="DerivationKernelVersion">Scorer version.</param>
/// <param name="DetectedAt">Source detection time.</param>
/// <param name="DecidedAt">Time of the verified decision.</param>
/// <param name="SourceProvenance">Original mailbox source category.</param>
/// <param name="RedactionState">Disclosure boundary for the event.</param>
/// <param name="RetentionClass">Retention boundary for the event.</param>
/// <param name="SourceVersion">Committed association revision.</param>
/// <param name="SchemaVersion">Decision schema version.</param>
/// <param name="CorrelationId">Correlation for the operation.</param>
/// <param name="SurfaceOrigin">Verified submission surface.</param>
/// <param name="DecisionNote">Empty on this transition. Rationale belongs to a separate event.</param>
/// <param name="DecisionNoteRedactionState">Redaction policy for linked rationale.</param>
/// <param name="PolicySnapshotVersion">Policy version at commit.</param>
/// <param name="DecisionAudit">Bound source, authority, slot and audit evidence.</param>
/// <param name="Candidates">Authorized candidates available for continued review.</param>
/// <param name="RescoredOnResume">True when the immutable source was rescored after candidate snapshot drift (Story 2.8 F5).</param>
/// <param name="Exclusions">Authorized exclusions observed when rescoring on resume.</param>
public sealed record MailboxEmailAssociationResumed(
    string AssociationId,
    string IntakeId,
    string TenantId,
    string ActorId,
    string ActorType,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    AssociationDecisionKind DecisionKind,
    IReadOnlyList<string> CandidateProjectIds,
    IReadOnlyList<AssociationEvidenceReference> EvidenceRefs,
    double ConfidenceScore,
    AssociationThresholdBand ThresholdBand,
    IReadOnlyList<AssociationReasonCode> ReasonCodes,
    string ThresholdPolicyVersion,
    string DerivationKernelVersion,
    DateTimeOffset DetectedAt,
    DateTimeOffset DecidedAt,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    long SourceVersion,
    string SchemaVersion,
    string CorrelationId,
    string SurfaceOrigin,
    string? DecisionNote,
    string DecisionNoteRedactionState,
    string PolicySnapshotVersion,
    AssociationDecisionAudit? DecisionAudit = null,
    IReadOnlyList<AssociationCandidate>? Candidates = null,
    bool RescoredOnResume = false,
    IReadOnlyList<AssociationExclusion>? Exclusions = null,
    string? RescoredPolicyDigest = null,
    AssociationThresholdPolicySnapshot? RescoredThresholds = null,
    IReadOnlyList<AssociationSignalClass>? RescoredRequiredEvidence = null) : IEventPayload;
