using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Operations;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>
/// Operations-owned SLO monitor that enforces the declared <see cref="DelayMailboxAssociationCorrectionPropagation"/>
/// transition when a correction propagation exceeds its M0/M1 (10m) or M2 (60m) deadline—even if the hosted workflow
/// worker stalled before invoking <see cref="CorrectionPropagationDelayActivity"/>.
/// Uses the exact same canonical <see cref="CorrectionImpactManifest.IncidentId"/> and pre-commit audit digest so
/// workflow-triggered and monitor-triggered P2 transitions converge idempotently on one incident.
/// </summary>
internal sealed class CorrectionPropagationSloMonitor(
    ICorrectionPropagationCommandWriter writer,
    IOperatorAlertSink operatorAlertSink,
    IAuditWriter auditWriter,
    ISystemClock clock,
    IChatBotMetrics? metrics = null,
    ICorrectionPropagationWorkflowStatusSink? statusSink = null)
{
    /// <summary>
    /// Evaluates one correction request against its frozen SLO deadline and, if overdue and incomplete,
    /// records the audited P2 <c>CorrectionDelayed</c> transition through the command writer.
    /// </summary>
    /// <param name="request">The immutable correction-propagation request carrying its frozen manifest.</param>
    /// <param name="reasonCode">Typed delay reason code (defaults to <see cref="CorrectionPropagationWorkflowFailureCodes.SloExceeded"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The monitor evaluation result.</returns>
    public async ValueTask<CorrectionPropagationSloMonitorResult> EvaluateOverdueAsync(
        CorrectionPropagationRequest request,
        string reasonCode = CorrectionPropagationWorkflowFailureCodes.SloExceeded,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        CorrectionImpactManifest manifest = request.RequireManifest();
        DateTimeOffset now = clock.UtcNow.ToUniversalTime();
        if (!CorrectionPropagationSlo.IsBreached(manifest.EstimatedCompletionAtUtc, now))
        {
            return new CorrectionPropagationSloMonitorResult("not-overdue");
        }

        GovernedOperationState current;
        try
        {
            current = await request.ReadCurrentAsync(writer, requireStart: false).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return new CorrectionPropagationSloMonitorResult(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
        }

        if (current.CorrectionPropagationCompletedAtUtc is not null)
        {
            return new CorrectionPropagationSloMonitorResult("already-completed");
        }

        // Already delayed with the committed canonical P2 incident: return idempotently without re-emitting
        // duplicate alerts or clobbering WorkflowRetryCount on the persisted operation status record.
        if (current.CorrectionIncident is { } existingIncident &&
            string.Equals(existingIncident.IncidentId, manifest.IncidentId, StringComparison.Ordinal))
        {
            return new CorrectionPropagationSloMonitorResult(
                CorrectionPropagationWorkflowStatuses.Delayed,
                existingIncident.IncidentId,
                DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole,
                DaprCorrectionPropagationCoordinator.DelayedNextSafeAction,
                nameof(RequestFailedWorkflowRetry));
        }

        CorrectionPropagationDelayActivity delayActivity = new(
            writer,
            operatorAlertSink,
            auditWriter,
            clock,
            metrics,
            statusSink);
        string outcome;
        try
        {
            outcome = await delayActivity
                .RunAsync(null!, new CorrectionPropagationDelayInput(request, reasonCode, now))
                .ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return new CorrectionPropagationSloMonitorResult(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
        }

        return outcome switch
        {
            CorrectionPropagationWorkflowStatuses.Completed => new CorrectionPropagationSloMonitorResult("already-completed"),
            CorrectionPropagationWorkflowStatuses.Delayed => new CorrectionPropagationSloMonitorResult(
                CorrectionPropagationWorkflowStatuses.Delayed,
                manifest.IncidentId,
                DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole,
                DaprCorrectionPropagationCoordinator.DelayedNextSafeAction,
                nameof(RequestFailedWorkflowRetry)),
            CorrectionPropagationWorkflowFailureCodes.AuditUnavailable => new CorrectionPropagationSloMonitorResult(
                CorrectionPropagationWorkflowFailureCodes.AuditUnavailable),
            _ => new CorrectionPropagationSloMonitorResult(CorrectionPropagationWorkflowFailureCodes.Unconfirmed),
        };
    }
}
