using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Projections;

namespace Hexalith.ChatBot.Server.Association.Scoring;

/// <summary>Request-local scoring inputs, never populated from the submitted command.</summary>
/// <param name="Source">Verified capture, absent if the deadline preceded its read.</param>
/// <param name="Policy">Effective policy used for generation.</param>
/// <param name="RuleTargets">Exact supplemental owner grants taken during generation.</param>
/// <param name="ScoreDigest">Binding to the entire normalized server result.</param>
internal sealed record AssociationScoringPreparation(
    MailboxAssociationContextView? Source,
    EffectiveAssociationPolicy? Policy,
    IReadOnlyList<string> RuleTargets,
    string ScoreDigest)
{
    /// <summary>Conversation ambiguity reported directly by the owner at scoring time.</summary>
    internal bool? OwnerConversationAmbiguous { get; init; }

    /// <summary>Repeats the owner lookup and refreshes commit proofs within the original scoring deadline.</summary>
    internal Func<Func<CancellationToken, Task>, CancellationToken, Task<bool?>>? VerifyOwnerAsync { get; init; }
}
