namespace Hexalith.ChatBot.UI.State.AssociationReview;

/// <summary>Metadata-only display model for an evaluated M1 correction-derived learned signal.</summary>
/// <param name="DatasetVersion">Separately versioned M1 learned-signal dataset identifier.</param>
/// <param name="SourceCorrectionId">Immutable successor correction identifier or redacted token.</param>
/// <param name="SourceAssociationId">Originating association workflow identifier.</param>
/// <param name="PolicySnapshotVersion">Policy snapshot version bound to the signal.</param>
/// <param name="FeatureKind">Finite metadata feature kind or redacted token.</param>
/// <param name="WeightClass">Bounded M1 weight class or redacted token.</param>
/// <param name="RawWeight">Recorded calibrated signal weight prior to M1 capping.</param>
/// <param name="AppliedContribution">Actual score contribution applied (zero when excluded or conflicting).</param>
/// <param name="CalibrationRunReference">Calibration run reference when calibrated and disclosable.</param>
/// <param name="RedactionState">Enforced redaction state token.</param>
/// <param name="ReasonCode">Typed explainable reason code wire token.</param>
public sealed record AssociationLearnedSignalModel(
    string DatasetVersion,
    string SourceCorrectionId,
    string SourceAssociationId,
    string PolicySnapshotVersion,
    string FeatureKind,
    string WeightClass,
    double RawWeight,
    double AppliedContribution,
    string? CalibrationRunReference,
    string RedactionState,
    string ReasonCode);
