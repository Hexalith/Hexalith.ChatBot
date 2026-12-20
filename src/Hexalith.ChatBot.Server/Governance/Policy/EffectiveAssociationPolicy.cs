using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>The server-selected thresholds and evidence semantics for one score.</summary>
/// <param name="Thresholds">The effective scoring thresholds and recorded version.</param>
/// <param name="Rules">The approved finite association rules.</param>
/// <param name="RequiredEvidence">The evidence classes required for automatic association.</param>
internal sealed record EffectiveAssociationPolicy(
    AssociationThresholdPolicySnapshot Thresholds,
    IReadOnlyList<MailboxRoutingRule> Rules,
    IReadOnlyList<AssociationSignalClass> RequiredEvidence)
{
    /// <summary>Gets the mailbox and source context pairs approved for each rule.</summary>
    internal IReadOnlyList<AssociationPolicyApprovedRuleBinding> RuleBindings { get; init; } = [];

    /// <summary>Gets whether M1 correction-derived learned evidence is permitted by tenant policy (default false).</summary>
    internal bool CorrectionEvidenceEnabled { get; init; }

    /// <summary>Uses the M0 defaults after the owner verifies that no override exists.</summary>
    internal static EffectiveAssociationPolicy DefaultM0 { get; } = new(AssociationThresholdPolicySnapshot.DefaultM0, [], []);
}
