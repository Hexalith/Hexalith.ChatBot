using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.EventStore.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>
/// Server-bound admission proof for <see cref="ReprocessEmailAssociation"/> linking a closed terminal
/// predecessor (<c>Rejected</c>, <c>Failed</c>, or <c>Skipped</c>) to its declared new <c>Received</c>
/// successor workflow without reopening the predecessor stream.
/// </summary>
public sealed record AssociationReprocessProof(
    string EnvelopeId,
    string ActorId,
    string ActorType,
    string Origin,
    string CorrelationId,
    string EnvelopeDigest,
    string AuthorityDigest,
    string InputDigest,
    string PredecessorAssociationId,
    string SuccessorAssociationId,
    string IntakeId,
    LifecycleState PredecessorLifecycleState,
    long PredecessorRevision,
    string PredecessorDecisionEnvelopeId,
    string PredecessorDecisionSlotId,
    string? ReservedSkipSuccessorId,
    string CaptureDigest,
    long CaptureVersion,
    string PolicyDigest,
    string ThresholdPolicyVersion,
    string DerivationKernelVersion,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    DateTimeOffset DetectedAt,
    DateTimeOffset CheckedAt,
    DateTimeOffset ExpiresAt,
    string Reason,
    string SupersedesWorkflowLink,
    string SupersededByWorkflowLink)
{
    /// <summary>Creates a verified reprocess proof binding the closed predecessor, immutable capture, and current policy.</summary>
    internal static AssociationReprocessProof Create(
        ReprocessEmailAssociation command,
        LifecycleState predecessorState,
        long predecessorRevision,
        string? reservedSkipSuccessorId,
        AssociationDecisionSourceSnapshot captureSource,
        string delivery,
        string actorId,
        string actorType,
        string origin,
        string correlationId,
        string envelopeDigest,
        string authorityDigest,
        DateTimeOffset checkedAt,
        DateTimeOffset expiresAt)
    {
        LifecycleReprocessPlan plan = LifecycleReprocessFactory.Create(
            predecessorState.ToString(),
            command.PredecessorAssociationId,
            command.SuccessorAssociationId);
        return new AssociationReprocessProof(
            delivery,
            actorId,
            actorType,
            origin,
            correlationId,
            envelopeDigest,
            authorityDigest,
            AssociationRoutingAudit.Digest(command),
            command.PredecessorAssociationId,
            command.SuccessorAssociationId,
            command.IntakeId,
            predecessorState,
            predecessorRevision,
            command.PredecessorDecisionEnvelopeId,
            command.DecisionSlotId,
            reservedSkipSuccessorId,
            captureSource.CaptureDigest!,
            captureSource.CaptureVersion,
            captureSource.PolicyDigest!,
            captureSource.ThresholdPolicyVersion,
            captureSource.DerivationKernelVersion,
            captureSource.SourceMailboxId,
            captureSource.SourceConversationId,
            captureSource.SourceThreadId,
            captureSource.DetectedAt,
            checkedAt,
            expiresAt,
            command.Reason,
            plan.SupersedesAuditLinkName,
            plan.SupersededByAuditLinkName);
    }

    /// <summary>Attaches this server-owned proof to the dispatched successor command payload.</summary>
    internal JsonElement Bind(ReprocessEmailAssociation command)
    {
        JsonObject payload = JsonSerializer.SerializeToNode(command)!.AsObject();
        payload["ReprocessProof"] = JsonSerializer.SerializeToNode(this);
        return JsonSerializer.SerializeToElement(payload);
    }

    /// <summary>Independently verifies the server-bound reprocess proof at the aggregate boundary.</summary>
    internal static AssociationReprocessProof? Read(ReprocessEmailAssociation command, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        try
        {
            using JsonDocument document = JsonDocument.Parse(envelope.Payload);
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("ReprocessProof", out JsonElement proofElement) ||
                proofElement.Deserialize<AssociationReprocessProof>() is not { } proof)
            {
                return null;
            }

            if (proof.PredecessorLifecycleState is not (LifecycleState.Rejected or LifecycleState.Failed or LifecycleState.Skipped))
            {
                return null;
            }

            if (!AssociationWorkflowId.TryParse(command.PredecessorAssociationId, out AssociationWorkflowId predId) || predId.Value != command.PredecessorAssociationId ||
                !AssociationWorkflowId.TryParse(command.SuccessorAssociationId, out AssociationWorkflowId succId) || succId.Value != command.SuccessorAssociationId ||
                !MailboxMessageIntakeId.TryParse(command.IntakeId, out MailboxMessageIntakeId intakeId) || intakeId.Value != command.IntakeId ||
                command.PredecessorAssociationId == command.SuccessorAssociationId ||
                command.PredecessorAssociationId == command.IntakeId ||
                command.SuccessorAssociationId == command.IntakeId ||
                !ChatBotOperationId.TryParse(command.PredecessorDecisionEnvelopeId, out ChatBotOperationId predEnv) || predEnv.Value != command.PredecessorDecisionEnvelopeId ||
                !ChatBotOperationId.TryParse(command.DecisionSlotId, out ChatBotOperationId slot) || slot.Value != command.DecisionSlotId ||
                !ChatBotOperationId.TryParse(envelope.MessageId, out ChatBotOperationId msg) || msg.Value != envelope.MessageId ||
                !ChatBotCorrelationId.TryParse(envelope.CorrelationId, out ChatBotCorrelationId corr) || corr.Value != envelope.CorrelationId ||
                string.IsNullOrWhiteSpace(command.Reason) ||
                !Operations.GovernedOperationAggregate.TrySanitizeDecisionNote(command.Reason, out _))
            {
                return null;
            }

            if (envelope.Domain != ChatBotEventStore.DomainName ||
                envelope.CommandType != nameof(ReprocessEmailAssociation) ||
                envelope.AggregateId != command.SuccessorAssociationId ||
                !AuditMetadata.IsSafeStableIdentifier(envelope.TenantId) ||
                !AuditMetadata.IsSafeStableIdentifier(envelope.UserId))
            {
                return null;
            }

            if (proof.PredecessorLifecycleState == LifecycleState.Skipped &&
                (string.IsNullOrWhiteSpace(proof.ReservedSkipSuccessorId) ||
                 !string.Equals(proof.ReservedSkipSuccessorId, command.SuccessorAssociationId, StringComparison.Ordinal)))
            {
                return null;
            }

            string actorType = envelope.Extensions?.GetValueOrDefault("actorType") ?? string.Empty;
            string origin = envelope.Extensions?.GetValueOrDefault("surfaceOrigin") ?? string.Empty;
            if (actorType != "human" || origin != "ui")
            {
                return null;
            }

            if (!DateTimeOffset.TryParseExact(envelope.Extensions?.GetValueOrDefault("decidedAt"), "O",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTimeOffset decided) ||
                decided < proof.CheckedAt || decided >= proof.ExpiresAt || proof.DetectedAt > proof.CheckedAt)
            {
                return null;
            }

            if (!AssociationDecisionAudit.Digest(proof.EnvelopeDigest) ||
                !AssociationDecisionAudit.Digest(proof.AuthorityDigest) ||
                !AssociationDecisionAudit.Digest(proof.PolicyDigest) ||
                !AssociationDecisionAudit.Digest(proof.CaptureDigest) ||
                proof.CaptureVersion <= 0 ||
                proof.EnvelopeId != envelope.MessageId ||
                proof.ActorId != envelope.UserId ||
                proof.ActorType != actorType ||
                proof.Origin != origin ||
                proof.CorrelationId != envelope.CorrelationId ||
                proof.PredecessorAssociationId != command.PredecessorAssociationId ||
                proof.SuccessorAssociationId != command.SuccessorAssociationId ||
                proof.IntakeId != command.IntakeId ||
                proof.PredecessorRevision != command.ExpectedRevision ||
                proof.PredecessorDecisionEnvelopeId != command.PredecessorDecisionEnvelopeId ||
                proof.PredecessorDecisionSlotId != command.DecisionSlotId ||
                proof.Reason != command.Reason ||
                proof.SupersedesWorkflowLink != LifecycleReprocessFactory.SupersedesWorkflowLink ||
                proof.SupersededByWorkflowLink != LifecycleReprocessFactory.SupersededByWorkflowLink ||
                proof.InputDigest != AssociationRoutingAudit.Digest(command))
            {
                return null;
            }

            return proof;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}
