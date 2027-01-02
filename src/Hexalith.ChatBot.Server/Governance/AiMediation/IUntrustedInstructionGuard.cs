using Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Pre-model and pre-tool boundary guard enforcing immutable origin, trust, and instruction-versus-data labels
/// and blocking untrusted instruction-like content with <c>untrusted-instruction-detected</c>.
/// MVP exposes no method to promote untrusted fragments into trusted instruction sources.
/// </summary>
internal interface IUntrustedInstructionGuard
{
    /// <summary>Evaluates candidate fragments and attempt contamination state before model or tool invocation.</summary>
    /// <param name="tenantId">Trusted tenant identifier.</param>
    /// <param name="projectId">Authorized project identifier.</param>
    /// <param name="attemptId">Optional attempt, proposal, or execution identifier tracked against contaminated resumption.</param>
    /// <param name="fragments">Candidate external, retrieved, model, or tool fragments.</param>
    /// <param name="excludedFragmentIds">Optional source IDs excluded or quarantined by the source-owner workflow for a new linked request.</param>
    /// <param name="supersedesAttemptId">Optional predecessor attempt ID linked to a new remediated request.</param>
    /// <returns>The containment decision and immutable validated fragment provenance records.</returns>
    AiUntrustedInstructionEvaluation EvaluateFragments(
        string tenantId,
        string projectId,
        string? attemptId,
        IReadOnlyList<AiContextFragmentInput> fragments,
        IReadOnlySet<string>? excludedFragmentIds = null,
        string? supersedesAttemptId = null);

    /// <summary>Checks whether the specified attempt was previously contaminated and cannot be resumed in place.</summary>
    /// <param name="tenantId">Trusted tenant identifier.</param>
    /// <param name="projectId">Authorized project identifier.</param>
    /// <param name="attemptId">Attempt, proposal, or execution identifier.</param>
    /// <returns><see langword="true"/> when the attempt is contaminated and requires a new linked request.</returns>
    bool IsContaminatedAttempt(string tenantId, string projectId, string attemptId);

    /// <summary>Returns whether a raw metadata token or text segment contains untrusted instruction-like content.</summary>
    /// <param name="text">Candidate untrusted text.</param>
    /// <returns><see langword="true"/> if untrusted instruction-like content is detected.</returns>
    bool ContainsUntrustedInstruction(string? text);

    /// <summary>Normalizes persisted or projected fragments to immutable untrusted-data and data-only boundary labels.</summary>
    /// <param name="fragments">Candidate fragment provenance records.</param>
    /// <returns>Immutable validated source fragment records.</returns>
    IReadOnlyList<ProjectConversationAiSourceFragment> EnforceImmutableFragmentBoundaries(
        IEnumerable<ProjectConversationAiSourceFragment>? fragments);
}
