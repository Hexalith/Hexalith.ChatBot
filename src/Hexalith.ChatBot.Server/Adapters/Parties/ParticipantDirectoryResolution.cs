using Hexalith.ChatBot.Server.Association.Participants;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Adapters.Parties;

internal sealed record ParticipantDirectoryResolution(
    ParticipantResolutionStatus Status,
    ResolvedMailboxParticipantReference? Resolved,
    UnresolvedMailboxParticipantEvidence? Unresolved,
    ParticipantEmailBindingProof? BindingProof = null)
{
    public static ParticipantDirectoryResolution FromResolved(ResolvedMailboxParticipantReference resolved)
        => new(ParticipantResolutionStatus.Resolved, resolved, null);

    public static ParticipantDirectoryResolution FromUnresolved(
        ParticipantDirectoryLookup lookup,
        ParticipantResolutionBlockedReason reason)
        => new(
            ParticipantResolutionStatus.Unresolved,
            null,
            new UnresolvedMailboxParticipantEvidence(
                lookup.SourceParticipantId,
                lookup.EvidenceReference,
                lookup.EvidenceFingerprint,
                reason,
                ParticipantResolutionMetadata.UnresolvedReviewActions));

    /// <summary>Constructs a response from the exact owner binding contract, not projection search.</summary>
    internal static ParticipantDirectoryResolution FromBinding(ParticipantEmailBindingProof proof)
        => new(ParticipantResolutionStatus.Resolved, null, null, proof);

}
