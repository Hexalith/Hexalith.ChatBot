using System.Collections.Immutable;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Owner-verified association evaluation evidence. Policy commands can only name its reference.</summary>
/// <param name="TenantId">The exact tenant scope of the evaluated policy.</param>
/// <param name="RunReference">The immutable evaluation run reference.</param>
/// <param name="PolicyFingerprint">The fingerprint of the complete evaluated association policy.</param>
/// <param name="SchemaVersion">The evaluated policy schema version.</param>
/// <param name="ScorerVersion">The evaluated scoring kernel version.</param>
/// <param name="DatasetVersion">The frozen dataset version.</param>
/// <param name="DatasetSha256">The frozen dataset's SHA-256 digest.</param>
/// <param name="EvaluationVersion">The version of the evaluation code.</param>
/// <param name="EvaluationEvidenceReference">
/// The immutable reference to owner-verified impact assessment, sampling and prevalence, adjudication, abstention results,
/// and the full two-sided Wilson interval reports.
/// </param>
/// <param name="OwnerRef">The qualification owner's opaque principal reference.</param>
/// <param name="IndependentApproverRef">The independent qualification approver's opaque principal reference.</param>
/// <param name="ApprovedAtUtc">The qualification approval time in UTC.</param>
/// <param name="ExpiresAtUtc">The qualification expiry in UTC.</param>
/// <param name="Status">The verification source's computed qualification status.</param>
/// <param name="Partitions">The exclusive primary partition result counts.</param>
internal sealed record AssociationCalibrationRun(
    string TenantId,
    string RunReference,
    string PolicyFingerprint,
    string SchemaVersion,
    string ScorerVersion,
    string DatasetVersion,
    string DatasetSha256,
    string EvaluationVersion,
    string EvaluationEvidenceReference,
    string OwnerRef,
    string IndependentApproverRef,
    DateTimeOffset ApprovedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    string Status,
    ImmutableArray<AssociationCalibrationPartitionResult> Partitions);
