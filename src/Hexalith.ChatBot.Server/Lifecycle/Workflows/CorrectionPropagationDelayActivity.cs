using Dapr.Workflow;

using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Observability;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal sealed class CorrectionPropagationDelayActivity(
    ICorrectionPropagationCommandWriter writer,
    IOperatorAlertSink operatorAlertSink,
    IAuditWriter auditWriter,
    ISystemClock clock,
    IChatBotMetrics? metrics = null,
    ICorrectionPropagationWorkflowStatusSink? statusSink = null)
    : WorkflowActivity<CorrectionPropagationDelayInput, string>
{
    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;
    private readonly ICorrectionPropagationWorkflowStatusSink _statusSink =
        statusSink ?? NullCorrectionPropagationWorkflowStatusSink.Instance;

    public override async Task<string> RunAsync(
        WorkflowActivityContext context,
        CorrectionPropagationDelayInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Request);
        CorrectionPropagationRequest request = input.Request;
        DateTimeOffset now = (input.ObservedAtUtc ?? clock.UtcNow).ToUniversalTime();
        string reason = input.ReasonCode;
        var manifest = request.ImpactManifest;
        MailboxAssociationCorrectionPropagationDelayed? incident = null;
        if (manifest is not null)
        {
            if (!CorrectionPropagationSlo.IsBreached(request.EstimatedCompletionAtUtc, now) ||
                !CorrectionImpactProof.ValidReason(reason))
            {
                throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
            }

            var state = await request.ReadCurrentAsync(writer, requireStart: false).ConfigureAwait(false);
            incident = state.CorrectionIncident;
            if (incident is null && state.CorrectionPropagationCompletedAtUtc is not null)
            {
                // All owners committed on time while the workflow was resuming.
                return CorrectionPropagationWorkflowStatuses.Completed;
            }
        }

        if (incident is not null)
        {
            now = incident.DelayedAtUtc.ToUniversalTime();
            reason = incident.ReasonCode;
        }

        DelayMailboxAssociationCorrectionPropagation command = new(
            request.AssociationId,
            request.CorrectionId,
            request.WorkflowInstanceId,
            request.SourceVersion,
            now,
            DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole,
            DaprCorrectionPropagationCoordinator.DelayedNextSafeAction,
            reason,
            DaprCorrectionPropagationCoordinator.SchemaVersion);
        if (manifest is null)
        {
            await writer.SubmitAsync(request, nameof(DelayMailboxAssociationCorrectionPropagation), command,
                CancellationToken.None).ConfigureAwait(false);
        }

        AuditEnvelope envelope = manifest is not null
            ? CorrectionImpactProof.DelayAudit(
                request.TenantId,
                request.AssociationId,
                request.CorrectionId,
                manifest.IncidentId,
                reason,
                request.CorrelationId,
                now)
            : AuditEnvelopeFactory.CorrectionPropagationDelayed(
                request.TenantId,
                request.AssociationId,
                request.CorrectionId,
                reason,
                DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole,
                DaprCorrectionPropagationCoordinator.DelayedNextSafeAction,
                request.CorrelationId,
                now);
        AuditWriteResult auditResult = incident is null
            ? await auditWriter.RecordPreCommitAsync(envelope, CancellationToken.None).ConfigureAwait(false)
            : AuditWriteResult.Success;
        if (!auditResult.Succeeded)
        {
            if (manifest is not null) { return CorrectionPropagationWorkflowFailureCodes.AuditUnavailable; }
            _metrics.RecordWorkflowLifecycle(
                request.TenantId,
                CorrectionPropagationWorkflowStatuses.Delayed,
                CorrectionPropagationWorkflowFailureCodes.AuditUnavailable);
            await _statusSink
                .ReportAsync(
                    request,
                    CorrectionPropagationWorkflowStatuses.Delayed,
                    workflowRetryCount: 0,
                    CorrectionPropagationWorkflowFailureCodes.AuditUnavailable,
                    CancellationToken.None)
                .ConfigureAwait(false);
            return CorrectionPropagationWorkflowFailureCodes.AuditUnavailable;
        }

        if (manifest is not null)
        {
            string digest = AssociationRoutingAudit.Digest(envelope);
            if (incident is null)
            {
                await writer.SubmitAsync(request, nameof(DelayMailboxAssociationCorrectionPropagation),
                    command with { AuditDigest = digest }, CancellationToken.None).ConfigureAwait(false);
                var current = await request.WaitForCommitAsync(
                    writer,
                    static state => state.CorrectionIncident is not null || state.CorrectionPropagationCompletedAtUtc is not null,
                    requireStart: false).ConfigureAwait(false);
                incident = current.CorrectionIncident;
                if (incident is null && current.CorrectionPropagationCompletedAtUtc is not null)
                {
                    return CorrectionPropagationWorkflowStatuses.Completed;
                }
            }

            // Delivery can resume after a crash only from the same committed, audited P2 incident.
            if (incident?.IncidentId != manifest.IncidentId || incident.Severity != "P2" || incident.AuditDigest != digest)
            {
                throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
            }
        }

        await operatorAlertSink
            .EmitAsync(
                new OperatorAlert(
                    OperatorAlertKind.CorrectionDelayed,
                    reason,
                    request.TenantId,
                    nameof(DelayMailboxAssociationCorrectionPropagation),
                    request.CorrelationId,
                    now,
                    P2IncidentLocator(manifest?.IncidentId ?? reason)),
                CancellationToken.None)
            .ConfigureAwait(false);
        _metrics.RecordWorkflowLifecycle(
            request.TenantId,
            CorrectionPropagationWorkflowStatuses.Delayed,
            reason);
        await _statusSink
            .ReportAsync(
                request,
                CorrectionPropagationWorkflowStatuses.Delayed,
                workflowRetryCount: 0,
                reason,
                CancellationToken.None)
            .ConfigureAwait(false);
        return CorrectionPropagationWorkflowStatuses.Delayed;
    }

    private static string P2IncidentLocator(string reasonCode)
        => $"correction-propagation-p2:{AuditMetadata.SafeOptionalToken(reasonCode) ?? "correction_delayed"}";
}
