using Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Result of pre-model/tool untrusted-instruction and immutable-boundary evaluation.
/// </summary>
/// <param name="IsDetected">Whether an untrusted instruction or contaminated-attempt resumption was detected.</param>
/// <param name="ReasonCode">Stable refusal reason code (<c>untrusted-instruction-detected</c>) when blocked, else <see langword="null"/>.</param>
/// <param name="RemediationAction">Safe remediation guidance requiring source exclusion/quarantine and a new linked request.</param>
/// <param name="QuarantinedFragmentReferences">Safe metadata-only references of quarantined fragments (never raw injection text).</param>
/// <param name="ValidatedFragments">Clean fragments carrying immutable <c>untrusted-data</c> and <c>data-only</c> provenance labels.</param>
internal sealed record AiUntrustedInstructionEvaluation(
    bool IsDetected,
    string? ReasonCode,
    string? RemediationAction,
    IReadOnlyList<string> QuarantinedFragmentReferences,
    IReadOnlyList<ProjectConversationAiSourceFragment> ValidatedFragments);
