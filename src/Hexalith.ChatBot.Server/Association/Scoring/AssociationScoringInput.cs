using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Association.Scoring;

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
    bool MalformedClaims = false)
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
