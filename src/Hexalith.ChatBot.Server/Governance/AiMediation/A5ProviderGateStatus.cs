namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Computed A5 live-AI provider release gate status per ARCH-39 / AD-12.
/// </summary>
internal enum A5ProviderGateStatus
{
    /// <summary>The A5 gate has not yet been approved; live production AI invocation is blocked.</summary>
    Open,

    /// <summary>An approved-current immutable A5 gate record authorizes live provider invocation.</summary>
    ApprovedCurrent,

    /// <summary>The A5 gate record expired and fails closed until re-approved.</summary>
    Expired,

    /// <summary>The A5 gate record was invalidated and fails closed.</summary>
    Invalidated,

    /// <summary>The A5 gate record was superseded by a newer candidate and fails closed.</summary>
    Superseded,
}
