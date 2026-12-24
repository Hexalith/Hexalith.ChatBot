using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Association.Scoring;

/// <summary>
/// Separately versioned M1 correction-derived learned-signal dataset record.
/// Carries metadata-only provenance and never stores raw email bodies, subjects, or unauthorized project data.
/// </summary>
/// <param name="SignalId">Stable metadata identifier for this learned signal.</param>
/// <param name="TenantId">Owning tenant boundary.</param>
/// <param name="TargetProjectId">Authorized destination project identifier established by the correction.</param>
/// <param name="PriorProjectId">Superseded project identifier replaced by the correction.</param>
/// <param name="SourceCorrectionId">Immutable successor correction identifier that originated this signal.</param>
/// <param name="SourceAssociationId">Originating association workflow identifier.</param>
/// <param name="SourceMailboxId">Metadata-only mailbox identifier matching the signal.</param>
/// <param name="SourceThreadId">Optional metadata-only thread identifier matching the signal.</param>
/// <param name="DatasetVersion">Separately versioned M1 dataset identifier.</param>
/// <param name="PolicySnapshotVersion">Policy snapshot version that authorized the correction signal.</param>
/// <param name="AuthorizationEvidenceRef">Metadata-only authorization proof reference for the target project.</param>
/// <param name="FeatureKind">Finite metadata feature kind (for example mailbox-source-correction or conversation-thread-correction).</param>
/// <param name="FeatureKey">Redacted metadata-only feature token.</param>
/// <param name="WeightClass">Bounded M1 weight class applied to the learned signal.</param>
/// <param name="Weight">Calibrated positive learned weight prior to M1 capping.</param>
/// <param name="CalibrationRunReference">Calibration run reference validating this M1 signal.</param>
/// <param name="IsCalibrated">Whether the signal passed M1 calibration.</param>
/// <param name="RedactionState">Enforced redaction state (must be metadata_only).</param>
/// <param name="ExplanationSummary">Safe non-leaking metadata explanation token.</param>
/// <param name="RecordedAtUtc">UTC timestamp when this dataset entry was recorded.</param>
/// <param name="ExpiresAtUtc">UTC timestamp when this dataset entry expires.</param>
/// <param name="EvidenceFingerprint">Stable fingerprint for this learned signal.</param>
internal sealed record CorrectionLearnedSignalRecord(
    string SignalId,
    string TenantId,
    string TargetProjectId,
    string PriorProjectId,
    string SourceCorrectionId,
    string SourceAssociationId,
    string SourceMailboxId,
    string? SourceThreadId,
    string DatasetVersion,
    string PolicySnapshotVersion,
    string AuthorizationEvidenceRef,
    string FeatureKind,
    string FeatureKey,
    string WeightClass,
    double Weight,
    string? CalibrationRunReference,
    bool IsCalibrated,
    string RedactionState,
    string? ExplanationSummary,
    DateTimeOffset RecordedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    string EvidenceFingerprint)
{
    /// <summary>Version identifier separating M1 correction-derived datasets from M0 deterministic signals.</summary>
    internal const string CurrentDatasetVersion = "association-learned.dataset.m1.v1";

    /// <summary>Checks structural metadata safety, OpenAPI field bounds, and required provenance fields.</summary>
    internal bool HasValidProvenance()
        => IsSafeLearnedToken(SignalId, 200) &&
            IsSafeLearnedToken(TenantId, 160) &&
            AssociationScoringInput.IsTenantProject(TargetProjectId, TenantId) &&
            !TargetProjectId.Contains('@') &&
            AssociationScoringInput.IsTenantProject(PriorProjectId, TenantId) &&
            !PriorProjectId.Contains('@') &&
            !string.Equals(PriorProjectId, TargetProjectId, StringComparison.Ordinal) &&
            IsSafeLearnedToken(SourceCorrectionId, 256) &&
            AssociationWorkflowId.TryParse(SourceAssociationId, out _) &&
            IsSafeLearnedToken(SourceMailboxId, 200) &&
            (SourceThreadId is null || IsSafeLearnedToken(SourceThreadId, 200)) &&
            string.Equals(DatasetVersion, CurrentDatasetVersion, StringComparison.Ordinal) &&
            IsSafeLearnedToken(PolicySnapshotVersion, 160) &&
            IsSafeLearnedToken(AuthorizationEvidenceRef, 256) &&
            IsSafeLearnedToken(FeatureKind, 120) &&
            IsSafeLearnedToken(FeatureKey, 256) &&
            IsSafeLearnedToken(WeightClass, 120) &&
            double.IsFinite(Weight) && Weight is > 0.0 and <= 1.0 &&
            (CalibrationRunReference is null || IsSafeLearnedToken(CalibrationRunReference, 160)) &&
            string.Equals(RedactionState, DeterministicAssociationScorer.MetadataOnlyRedactionState, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(ExplanationSummary) &&
            ExplanationSummary.Length <= 256 &&
            !ExplanationSummary.Contains('@') &&
            !ExplanationSummary.Any(char.IsControl) &&
            IsSafeLearnedToken(EvidenceFingerprint, 128) &&
            RecordedAtUtc != default &&
            RecordedAtUtc.Offset == TimeSpan.Zero &&
            ExpiresAtUtc != default &&
            ExpiresAtUtc.Offset == TimeSpan.Zero &&
            ExpiresAtUtc > RecordedAtUtc;

    internal static bool IsSafeLearnedToken(string? value, int maxLength)
        => AuditMetadata.IsSafeStableIdentifier(value) &&
            value!.Length <= maxLength &&
            !value.Contains('@');
}
