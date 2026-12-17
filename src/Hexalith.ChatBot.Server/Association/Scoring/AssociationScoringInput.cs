using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Association.Scoring;

/// <summary>Contains the source and owner evidence for one deterministic scoring execution.</summary>
/// <param name="AssociationId">The association workflow identifier.</param>
/// <param name="IntakeId">The immutable source intake identifier.</param>
/// <param name="SourceMailboxId">The verified mailbox identifier.</param>
/// <param name="SourceConversationId">The verified conversation identifier.</param>
/// <param name="SourceThreadId">The optional verified thread identifier.</param>
/// <param name="Signals">The prepared evidence signals.</param>
/// <param name="AuthorizedCandidates">The owner-corroborated candidates.</param>
/// <param name="Exclusions">The owner-provided exclusions in authorized scope.</param>
/// <param name="ThresholdPolicy">The resolved thresholds and policy version.</param>
/// <param name="DetectedAt">The scoring time.</param>
/// <param name="CorrelationId">The request correlation identifier.</param>
/// <param name="ExternalSender">The external-sender posture recorded at intake.</param>
/// <param name="StrictnessPolicy">The recorded strictness policy used for authenticity routing.</param>
/// <param name="Authenticity">The authenticity evidence recorded at intake.</param>
/// <param name="DirectoryAvailable">Whether the owner evidence was available.</param>
/// <param name="MalformedClaims">Whether the caller's nominations failed structural checks.</param>
/// <param name="RequiredEvidence">The configured required classes for governed scoring.</param>
/// <param name="PreparationFailure">The safe reason for an unusable scoring preparation.</param>
/// <param name="OwnerConversationAmbiguous">Whether the owner requires review of the conversation resolution.</param>
internal sealed record AssociationScoringInput(
    string AssociationId,
    string IntakeId,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    IReadOnlyList<AssociationDeterministicSignal> Signals,
    IReadOnlyList<ProjectAssociationCandidateEvidence> AuthorizedCandidates,
    IReadOnlyList<AssociationExclusion> Exclusions,
    AssociationThresholdPolicySnapshot ThresholdPolicy,
    DateTimeOffset DetectedAt,
    string CorrelationId,
    MailboxExternalSenderPosture? ExternalSender = null,
    MailboxAuthenticityStrictnessPolicySnapshot? StrictnessPolicy = null,
    MailboxAuthenticityMetadata? Authenticity = null,
    bool DirectoryAvailable = true,
    bool MalformedClaims = false,
    IReadOnlyList<AssociationSignalClass>? RequiredEvidence = null,
    AssociationReasonCode? PreparationFailure = null,
    bool OwnerConversationAmbiguous = false)
{
    /// <summary>Identifies signal classes eligible for deterministic M0 scoring.</summary>
    internal static bool IsM0Signal(AssociationDeterministicSignal signal)
        => signal.SignalClass is AssociationSignalClass.ExplicitProjectIdentifier
            or AssociationSignalClass.MailboxRoutingRule or AssociationSignalClass.ConversationThreadIdentifier;

    /// <summary>Checks the signal identity, evidence metadata, and confidence value.</summary>
    internal static bool IsWellFormed(AssociationDeterministicSignal signal)
        => AuditMetadata.IsSafeStableIdentifier(signal.ProjectId) &&
            AuditMetadata.IsSafeStableIdentifier(signal.EvidenceReference) &&
            AuditMetadata.IsSafeStableIdentifier(signal.EvidenceFingerprint) &&
            double.IsFinite(signal.Weight) && signal.Weight is >= 0.0 and <= 1.0;

    /// <summary>Orders eligible evidence for stable summation and serialization.</summary>
    internal static IOrderedEnumerable<AssociationDeterministicSignal> OrderSignals(IEnumerable<AssociationDeterministicSignal> signals)
        => signals.OrderBy(static signal => signal.ProjectId, StringComparer.Ordinal)
            .ThenBy(static signal => SignalPrecedence(signal.SignalClass))
            .ThenBy(static signal => signal.EvidenceReference, StringComparer.Ordinal)
            .ThenBy(static signal => signal.EvidenceFingerprint, StringComparer.Ordinal);

    /// <summary>Checks the Project identifier and its tenant qualifier when present.</summary>
    internal static bool IsTenantProject(string? projectId, string tenantId)
    {
        if (projectId is null || !AuditMetadata.IsSafeStableIdentifier(projectId))
        {
            return false;
        }

        int separator = projectId.IndexOf(':', StringComparison.Ordinal);
        return separator < 0 || projectId.AsSpan(0, separator).SequenceEqual(tenantId);
    }

    private static int SignalPrecedence(AssociationSignalClass signalClass)
        => signalClass switch
        {
            AssociationSignalClass.ExplicitProjectIdentifier => 0,
            AssociationSignalClass.MailboxRoutingRule => 1,
            AssociationSignalClass.ConversationThreadIdentifier => 2,
            _ => 3,
        };
}
