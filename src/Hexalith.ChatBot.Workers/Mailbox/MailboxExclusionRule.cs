namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// Explicit out-of-scope mailbox exclusion rule evaluated before downstream capture so matching
/// messages record terminal <c>Skipped</c> with a finite reason and zero downstream artifacts.
/// </summary>
/// <param name="RuleId">Stable identifier of the exclusion rule.</param>
/// <param name="RuleKind">Closed rule kind: <c>folder</c>, <c>sender-domain</c>, <c>sender-address</c>, or <c>event-kind</c>.</param>
/// <param name="MatchValue">Case-insensitive value to exclude.</param>
/// <param name="ReasonCode">Finite skip reason code.</param>
public sealed record MailboxExclusionRule(
    string RuleId,
    string RuleKind,
    string MatchValue,
    string ReasonCode = "mailbox_out_of_scope_skipped");
