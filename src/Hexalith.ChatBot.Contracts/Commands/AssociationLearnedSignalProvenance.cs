using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Inspectable provenance for an M1 correction-derived learned signal evaluated during association scoring.
/// </summary>
/// <param name="DatasetVersion">Separately versioned M1 learned-signal dataset identifier.</param>
/// <param name="SourceCorrectionId">Immutable successor correction identifier that originated the signal.</param>
/// <param name="SourceAssociationId">Association workflow identifier that originated the correction.</param>
/// <param name="PolicySnapshotVersion">Tenant policy snapshot version that authorized the signal.</param>
/// <param name="AuthorizationEvidenceRef">Metadata-only reference to the authorization proof for the target project.</param>
/// <param name="FeatureKind">Finite metadata feature kind used to match the signal.</param>
/// <param name="FeatureKey">Redacted metadata-only feature token.</param>
/// <param name="WeightClass">Bounded M1 weight class applied to the learned signal.</param>
/// <param name="RawWeight">Recorded calibrated signal weight prior to M1 capping.</param>
/// <param name="AppliedContribution">Actual score contribution applied (zero when excluded or conflicting).</param>
/// <param name="CalibrationRunReference">Calibration run reference validating the M1 learned signal.</param>
/// <param name="RedactionState">Redaction state enforced on the signal metadata.</param>
/// <param name="ReasonCode">Typed explainable reason code for inclusion, exclusion, or conflict.</param>
/// <param name="RecordedAtUtc">UTC timestamp when the signal was recorded.</param>
/// <param name="ExpiresAtUtc">UTC timestamp when the signal expires.</param>
public sealed record AssociationLearnedSignalProvenance(
    string DatasetVersion,
    string SourceCorrectionId,
    string SourceAssociationId,
    string PolicySnapshotVersion,
    string AuthorizationEvidenceRef,
    string FeatureKind,
    string FeatureKey,
    string WeightClass,
    double RawWeight,
    double AppliedContribution,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? CalibrationRunReference,
    string RedactionState,
    AssociationReasonCode ReasonCode,
    DateTimeOffset RecordedAtUtc,
    DateTimeOffset ExpiresAtUtc)
{
    /// <summary>Authorized Project scope for disclosure. Omitted on redacted evaluations.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TargetProjectId { get; init; }
}
