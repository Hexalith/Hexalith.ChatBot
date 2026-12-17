using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Resolves the complete current set of capture-verified bindings for an exact tenant selector.</summary>
internal interface IAssociationPolicyRuleScopeSource
{
    /// <summary>Returns null when the selector's owner cannot verify its complete current scope.</summary>
    ValueTask<AssociationPolicyRuleScope?> ReadAsync(string tenantId, MailboxRoutingRuleKind kind, string selector, CancellationToken token);
}
