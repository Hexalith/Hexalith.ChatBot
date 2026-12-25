using Dapr.Workflow;

using Hexalith.ChatBot.Server.Association;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal sealed class CorrectionPropagationStartActivity(
    ICorrectionPropagationCommandWriter writer,
    ICorrectionPropagationWorkflowStatusSink? statusSink = null)
    : WorkflowActivity<CorrectionPropagationStartInput, bool>
{
    private readonly ICorrectionPropagationWorkflowStatusSink _statusSink =
        statusSink ?? NullCorrectionPropagationWorkflowStatusSink.Instance;

    public override async Task<bool> RunAsync(
        WorkflowActivityContext context,
        CorrectionPropagationStartInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Request);
        CorrectionPropagationRequest request = input.Request;

        if (request.ImpactManifest is not null)
        {
            if (!request.RequireManifest().StoreKeys.SequenceEqual(input.Scope, StringComparer.Ordinal))
            {
                throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
            }

            var previous = await request.ReadCurrentAsync(writer, requireStart: false).ConfigureAwait(false);
            if (previous.CorrectionPropagationStartedAtUtc is not null)
            {
                _ = await request.ReadCurrentAsync(writer).ConfigureAwait(false);
                return true;
            }
        }

        await writer.SubmitAsync(
            request,
            nameof(StartMailboxAssociationCorrectionPropagation),
            new StartMailboxAssociationCorrectionPropagation(
                request.AssociationId,
                request.IntakeId,
                request.CorrectionId,
                request.WorkflowInstanceId,
                request.PriorProjectId,
                request.CorrectedProjectId,
                input.Scope,
                request.SourceVersion,
                request.StartedAtUtc,
                request.EstimatedCompletionAtUtc,
                DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole,
                DaprCorrectionPropagationCoordinator.PendingNextSafeAction,
                DaprCorrectionPropagationCoordinator.SchemaVersion),
            CancellationToken.None)
            .ConfigureAwait(false);

        if (request.ImpactManifest is not null)
        {
            var current = await request.WaitForCommitAsync(writer, static _ => true, requireStart: true).ConfigureAwait(false);
            if (current.CorrectionIncident is not null || current.CorrectionPropagationCompletedAtUtc is not null)
            {
                return true;
            }
        }

        await _statusSink
            .ReportAsync(
                request,
                CorrectionPropagationWorkflowStatuses.Started,
                workflowRetryCount: 0,
                CorrectionPropagationWorkflowFailureCodes.None,
                CancellationToken.None)
            .ConfigureAwait(false);
        return true;
    }
}
