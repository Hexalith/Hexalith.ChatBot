using Hexalith.ChatBot.UI.Design;

namespace Hexalith.ChatBot.UI.State.AssociationReview;

public sealed record AssociationCandidateModel(
    string ProjectId,
    string DisplayLabel,
    double ConfidenceScore,
    int Rank,
    IReadOnlyList<string> ReasonCodes,
    IReadOnlyList<AssociationEvidenceModel> Evidence,
    bool RequiredEvidenceComplete)
{
    /// <summary>Metadata-only M1 learned-signal provenance applied to this candidate.</summary>
    public IReadOnlyList<AssociationLearnedSignalModel> LearnedSignals { get; init; } = [];
}
