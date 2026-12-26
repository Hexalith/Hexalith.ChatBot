using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>
/// Server-bound refreshed scoring snapshot produced during <see cref="ResumeEmailAssociationReview"/>
/// when candidate rename, archival, exclusion, signal, or threshold-policy drift occurred while deferred
/// (Story 2.8 F5 / Story 2.13 AC3).
/// </summary>
public sealed record AssociationRescoredSnapshot(
    IReadOnlyList<AssociationCandidate> Candidates,
    IReadOnlyList<AssociationExclusion> Exclusions,
    double ConfidenceScore,
    AssociationThresholdBand ThresholdBand,
    IReadOnlyList<AssociationReasonCode> ReasonCodes,
    string ThresholdPolicyVersion,
    string PolicyDigest,
    string DerivationKernelVersion,
    AssociationThresholdPolicySnapshot Thresholds,
    DateTimeOffset RescoredAtUtc,
    IReadOnlyList<AssociationSignalClass>? RequiredEvidence = null);
