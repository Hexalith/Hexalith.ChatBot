namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal interface ICorrectedContextReadinessPolicy
{
    ValueTask<CorrectedContextReadiness> EvaluateAsync(
        string tenantId,
        string associationId,
        long sourceVersion,
        CancellationToken cancellationToken);

    ValueTask<CorrectedContextReadiness> EvaluateAssociationContextAsync(
        string tenantId,
        string associationId,
        CancellationToken cancellationToken)
        => ValueTask.FromResult(new CorrectedContextReadiness(true, Association.CorrectionPropagationStatuses.Complete, "none", []));

    ValueTask<CorrectedContextReadiness> EvaluateProjectAsync(
        string tenantId,
        string projectId,
        CancellationToken cancellationToken)
        => ValueTask.FromResult(new CorrectedContextReadiness(true, Association.CorrectionPropagationStatuses.Complete, "none", []));
}
