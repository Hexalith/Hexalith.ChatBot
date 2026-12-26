using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>
/// Initializes a new audit-linked <c>Received</c> association workflow on <see cref="AssociationId"/>
/// (<c>SuccessorAssociationId</c>) from a closed terminal <c>Rejected</c>, <c>Failed</c>, or <c>Skipped</c>
/// predecessor stream without reopening or mutating the predecessor.
/// </summary>
public sealed record MailboxEmailAssociationReprocessed(
    string AssociationId,
    string PredecessorAssociationId,
    string SupersedesAssociationId,
    LifecycleState PredecessorLifecycleState,
    long PredecessorRevision,
    string PredecessorDecisionEnvelopeId,
    string PredecessorDecisionSlotId,
    string IntakeId,
    string TenantId,
    string ActorId,
    string ActorType,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    string Reason,
    string ThresholdPolicyVersion,
    string DerivationKernelVersion,
    DateTimeOffset DetectedAt,
    DateTimeOffset ReprocessedAt,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    long SourceVersion,
    string SchemaVersion,
    string CorrelationId,
    string SurfaceOrigin,
    string SupersedesWorkflowLink,
    string SupersededByWorkflowLink,
    string CaptureDigest,
    long CaptureVersion,
    string PolicyDigest,
    AssociationReprocessProof Proof) : IEventPayload;
