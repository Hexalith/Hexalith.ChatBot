using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Projections;

namespace Hexalith.ChatBot.Server.Lifecycle.Attachments;

internal sealed record ProjectAiContextPackageAssemblyRequest(
    string TenantId,
    string ProjectId,
    IReadOnlyList<ProjectConversationItemView> Items,
    string CorrelationId,
    bool CorrectedContextBlocked = false)
{
    /// <summary>Gets optional candidate external, retrieved, model, or tool fragments to inspect and stamp with immutable boundaries.</summary>
    public IReadOnlyList<AiContextFragmentInput>? CandidateFragments { get; init; }

    /// <summary>Gets optional source evidence IDs excluded or quarantined through the source-owner workflow for a new linked request.</summary>
    public IReadOnlySet<string>? ExcludedFragmentIds { get; init; }

    /// <summary>Gets an optional attempt or proposal identifier tracked against contaminated-attempt resumption.</summary>
    public string? AttemptId { get; init; }

    /// <summary>Gets an optional predecessor attempt identifier linked when remediating via a new linked request.</summary>
    public string? SupersedesAttemptId { get; init; }

    /// <summary>Gets an optional untrusted-instruction guard override; defaults to <see cref="Governance.AiMediation.UntrustedInstructionGuard.Instance"/>.</summary>
    public IUntrustedInstructionGuard? UntrustedInstructionGuard { get; init; }
}
