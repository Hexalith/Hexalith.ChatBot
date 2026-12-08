namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Immutable metadata-only gate evidence record for exact-candidate release-gate verification (A6 or A13).
/// </summary>
/// <param name="GateId">Exact gate identifier (<c>A6</c> or <c>A13</c>).</param>
/// <param name="Status">Computed status of the gate record.</param>
/// <param name="GateSetId">Immutable release-governance gate-set identifier shared across all required gates (AD-12).</param>
/// <param name="CandidateRevision">Exact candidate revision bound to this gate record.</param>
/// <param name="ExpiresAtUtc">Explicit UTC expiry timestamp of this gate approval.</param>
/// <param name="IsSyntheticOrMetadataOnly">
/// When <see langword="true"/>, marks the evidence as synthetic or metadata-only and therefore non-qualifying for production activation.
/// </param>
/// <param name="EvidenceDigest">Optional bounded digest token of the underlying evidence bundle.</param>
public sealed record GovernanceGateEvidence(
    string GateId,
    GovernanceGateStatus Status,
    string? GateSetId,
    string? CandidateRevision,
    DateTimeOffset? ExpiresAtUtc,
    bool IsSyntheticOrMetadataOnly = false,
    string? EvidenceDigest = null);
