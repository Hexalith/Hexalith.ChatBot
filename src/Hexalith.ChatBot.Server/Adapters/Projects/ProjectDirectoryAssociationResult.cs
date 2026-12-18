using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Association.Scoring;

namespace Hexalith.ChatBot.Server.Adapters.Projects;

/// <summary>Returns corroborated, displayable Projects evidence and the owner's ambiguity posture.</summary>
/// <param name="IsAvailable">Whether the owner evidence was available.</param>
/// <param name="Candidates">The candidates in the exact requested scope.</param>
/// <param name="Exclusions">Disclosable exclusions in the exact requested scope.</param>
/// <param name="ConversationAmbiguous">Whether the owner requires review of the conversation resolution.</param>
/// <param name="OwnerConversationAmbiguous">Owner ambiguity independent of disagreement among nominated Projects.</param>
internal sealed record ProjectDirectoryAssociationResult(
    bool IsAvailable,
    IReadOnlyList<ProjectAssociationCandidateEvidence> Candidates,
    IReadOnlyList<AssociationExclusion> Exclusions,
    bool ConversationAmbiguous = false,
    bool? OwnerConversationAmbiguous = null)
{
    /// <summary>Returns an unavailable result without candidates.</summary>
    public static ProjectDirectoryAssociationResult Unavailable(IReadOnlyList<AssociationExclusion>? exclusions = null)
        => new(false, [], exclusions ?? []);
}
