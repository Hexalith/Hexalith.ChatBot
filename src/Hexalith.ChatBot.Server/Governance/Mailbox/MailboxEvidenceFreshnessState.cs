namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Closed freshness posture for each evidence dimension required to keep a governed mailbox source active.
/// </summary>
public enum MailboxEvidenceFreshnessState
{
    /// <summary>Current, owner-verified evidence within freshness bounds.</summary>
    Current,

    /// <summary>Required evidence has not been observed.</summary>
    Missing,

    /// <summary>Observed evidence has exceeded its freshness window.</summary>
    Stale,

    /// <summary>Observed evidence failed schema, binding, or integrity validation.</summary>
    Malformed,

    /// <summary>The authoritative owner or provider source could not be reached.</summary>
    Unavailable,
}
