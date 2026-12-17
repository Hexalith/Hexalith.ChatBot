namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Reads immutable association evaluation evidence from the independent qualification owner.</summary>
internal interface IAssociationCalibrationSource
{
    /// <summary>
    /// Resolves an exact tenant-scoped run after independently verifying its evaluation and adjudication evidence,
    /// signer authority and independence, and current deployment and dataset bindings.
    /// </summary>
    /// <remarks>
    /// The qualification owner attests the affected populations, prevalence, abstention and complete confidence interval
    /// reporting in the immutable evidence named by <see cref="AssociationCalibrationRun.EvaluationEvidenceReference"/>.
    /// </remarks>
    /// <param name="tenantId">The trusted tenant scope.</param>
    /// <param name="runReference">The opaque run reference in the proposal.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The verified record, or null if the evidence cannot be verified.</returns>
    ValueTask<AssociationCalibrationRun?> ResolveAsync(string tenantId, string runReference, CancellationToken cancellationToken);
}
