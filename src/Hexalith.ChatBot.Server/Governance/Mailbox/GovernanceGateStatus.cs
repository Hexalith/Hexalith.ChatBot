namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Closed computed status for an immutable increment gate record (A6, A13) per the PRD addendum contract.
/// </summary>
public enum GovernanceGateStatus
{
    /// <summary>Gate remains open or failed required thresholds.</summary>
    Open,

    /// <summary>Gate is approved, unexpired, matched to exact candidate/dependency/environment, and not invalidated.</summary>
    ApprovedCurrent,

    /// <summary>Gate approval timestamp elapsed past its explicit expiry.</summary>
    Expired,

    /// <summary>Gate was revoked or invalidated by candidate, policy, or owner-contract drift.</summary>
    Invalidated,

    /// <summary>Gate record was superseded by a newer immutable record.</summary>
    Superseded,
}
