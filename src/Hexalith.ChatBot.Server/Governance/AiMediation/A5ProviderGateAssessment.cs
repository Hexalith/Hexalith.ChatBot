namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Computed A5 provider gate assessment for runtime invocation-origin honesty without exposing raw gate-set IDs to Project views.
/// </summary>
/// <param name="Status">Computed A5 gate status.</param>
/// <param name="SafeReasonCode">Safe machine reason token for Project surfaces.</param>
/// <param name="OwnerRole">Responsible owner role for A5 qualification.</param>
/// <param name="AssessedAtUtc">UTC timestamp when the gate status was evaluated.</param>
internal sealed record A5ProviderGateAssessment(
    A5ProviderGateStatus Status,
    string SafeReasonCode,
    string OwnerRole,
    DateTimeOffset AssessedAtUtc)
{
    /// <summary>Gets a value indicating whether live production AI provider invocation is currently permitted.</summary>
    public bool IsLiveInvocationPermitted => Status == A5ProviderGateStatus.ApprovedCurrent;
}
