using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>
/// Closes an association workflow in terminal <c>Failed</c> state after retry exhaustion or a non-retryable
/// pre-decision failure while preserving the immutable source capture for authorized reprocessing.
/// </summary>
public sealed record MailboxEmailAssociationFailed(
    string AssociationId,
    string IntakeId,
    string TenantId,
    string ActorId,
    string ActorType,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    string FailureReasonCode,
    int AttemptCount,
    string RetryProfileVersion,
    string OwnerRole,
    string ManualRecoveryCommand,
    IReadOnlyList<AssociationReasonCode> ReasonCodes,
    string ThresholdPolicyVersion,
    string DerivationKernelVersion,
    DateTimeOffset DetectedAt,
    DateTimeOffset FailedAt,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    long SourceVersion,
    string SchemaVersion,
    string CorrelationId,
    string SurfaceOrigin,
    string PolicySnapshotVersion,
    AssociationDecisionAudit? DecisionAudit = null) : IEventPayload;
