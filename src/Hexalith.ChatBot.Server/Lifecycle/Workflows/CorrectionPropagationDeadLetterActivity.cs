using Dapr.Workflow;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Redaction;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Observability;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>
/// Records a tenant-partitioned dead-letter entry with pre-commit audit and safe status projection when a
/// correction-propagation workflow encounters a non-retryable fault or exhausts its approved retry ceiling.
/// </summary>
internal sealed class CorrectionPropagationDeadLetterActivity(
    ICorrectionPropagationDeadLetterStore deadLetterStore,
    IAuditWriter auditWriter,
    IOperatorAlertSink operatorAlertSink,
    ISystemClock clock,
    IChatBotMetrics? metrics = null,
    ICorrectionPropagationWorkflowStatusSink? statusSink = null)
    : WorkflowActivity<CorrectionPropagationDeadLetterInput, bool>
{
    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;
    private readonly ICorrectionPropagationWorkflowStatusSink _statusSink =
        statusSink ?? NullCorrectionPropagationWorkflowStatusSink.Instance;

    /// <inheritdoc/>
    public override async Task<bool> RunAsync(
        WorkflowActivityContext context,
        CorrectionPropagationDeadLetterInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Request);
        CorrectionPropagationRequest request = input.Request;
        DateTimeOffset now = clock.UtcNow.ToUniversalTime();
        string safeReason = CorrectionImpactProof.ValidReason(input.TerminalReasonCode)
            ? input.TerminalReasonCode
            : CorrectionPropagationWorkflowFailureCodes.PermanentFailure;
        string profileVersion = AuditMetadata.IsSafeStableIdentifier(input.RetryProfileVersion)
            ? input.RetryProfileVersion
            : CorrectionPropagationRetryProfile.VersionV1;
        string[] remaining = input.RemainingStoreKeys?
            .Where(static key => !string.IsNullOrWhiteSpace(key))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray() ?? [];

        string idempotencyKey = AssociationRoutingAudit.Digest(new
        {
            request.TenantId,
            request.WorkflowInstanceId,
            request.CorrectionId,
            safeReason,
            profileVersion,
            Kind = "dead-letter",
        });
        int attemptCount = Math.Max(1, input.AttemptCount);
        int retryCount = Math.Max(0, input.RetryCount);
        AuditEnvelope envelope = new(
            request.TenantId,
            CorrectionImpactManifest.Coordinator,
            "system",
            nameof(CorrectionPropagationDeadLetterActivity),
            request.AssociationId,
            "dead-letter",
            safeReason,
            request.CorrelationId,
            now,
            request.PolicySnapshotVersion ?? "chatbot.gateway.policy-snapshot.v1",
            [
                $"operation:{request.OperationId}",
                $"correction:{request.CorrectionId}",
                $"workflow:{request.WorkflowInstanceId}",
                $"retry-profile:{profileVersion}",
                $"attempts:{attemptCount}",
                $"owner:{DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole}",
                $"manual-recovery:{nameof(RequestFailedWorkflowRetry)}",
            ],
            idempotencyKey,
            "Correcting->DeadLettered",
            CoarseUserFacingRedactionStage.MetadataOnlyDecision,
            "dead-lettered",
            AuditCommitPhase.PreCommit,
            "chatbot.audit-envelope.v1",
            null,
            "worker");

        AuditWriteResult auditResult = await auditWriter
            .RecordPreCommitAsync(envelope, CancellationToken.None)
            .ConfigureAwait(false);
        if (!auditResult.Succeeded)
        {
            return false;
        }

        CorrectionPropagationDeadLetterEntry entry = new(
            request.TenantId,
            request.AssociationId,
            request.CorrectionId,
            request.WorkflowInstanceId,
            request.OperationId,
            request.CorrelationId,
            profileVersion,
            attemptCount,
            safeReason,
            remaining,
            DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole,
            DaprCorrectionPropagationCoordinator.DelayedNextSafeAction,
            nameof(RequestFailedWorkflowRetry),
            now);
        await deadLetterStore.RecordAsync(entry, CancellationToken.None).ConfigureAwait(false);

        await operatorAlertSink
            .EmitAsync(
                new OperatorAlert(
                    OperatorAlertKind.CorrectionDelayed,
                    safeReason,
                    request.TenantId,
                    nameof(CorrectionPropagationDeadLetterActivity),
                    request.CorrelationId,
                    now,
                    $"correction-propagation-dead-letter:{AuditMetadata.SafeOptionalToken(safeReason) ?? "dead_letter"}"),
                CancellationToken.None)
            .ConfigureAwait(false);

        _metrics.RecordWorkflowLifecycle(request.TenantId, input.WorkflowStatus, safeReason);
        await _statusSink
            .ReportAsync(
                request,
                input.WorkflowStatus,
                retryCount,
                safeReason,
                CancellationToken.None)
            .ConfigureAwait(false);
        return true;
    }
}
