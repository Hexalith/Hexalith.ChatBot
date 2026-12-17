namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>A mailbox and context approved for application of one association rule.</summary>
/// <param name="RoutingRuleId">The exact approved rule identity.</param>
/// <param name="MailboxId">The verified mailbox identifier.</param>
/// <param name="SourceContext">The verified mailbox source context.</param>
internal sealed record AssociationPolicyApprovedRuleBinding(string RoutingRuleId, string MailboxId, string SourceContext);
