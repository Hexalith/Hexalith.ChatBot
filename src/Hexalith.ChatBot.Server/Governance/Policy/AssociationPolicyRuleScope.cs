using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>A current owner observation of the capture scope for a mailbox selector.</summary>
/// <param name="TenantId">The tenant whose mailbox bindings were verified.</param>
/// <param name="SelectorKind">The finite selector kind.</param>
/// <param name="Selector">The exact selector value.</param>
/// <param name="Version">The immutable owner scope version.</param>
/// <param name="ObservedAtUtc">The UTC time of the owner observation.</param>
/// <param name="ExpiresAtUtc">The UTC expiry of the owner observation.</param>
/// <param name="Bindings">The complete capture-verified mailbox bindings.</param>
internal sealed record AssociationPolicyRuleScope(
    string TenantId,
    MailboxRoutingRuleKind SelectorKind,
    string Selector,
    string Version,
    DateTimeOffset ObservedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    IReadOnlyList<AssociationPolicySourceBinding> Bindings);
