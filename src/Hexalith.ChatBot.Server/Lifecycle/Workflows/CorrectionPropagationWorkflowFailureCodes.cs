namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal static class CorrectionPropagationWorkflowFailureCodes
{
    /// <summary>The native stream has not confirmed the exact correction or owner evidence.</summary>
    public const string Unconfirmed = "association_correction_unconfirmed";
    /// <summary>At least one frozen item remains outstanding beyond its deadline.</summary>
    public const string SloExceeded = "association_correction_slo_exceeded";
    public const string None = "none";
    public const string WorkflowUnavailable = "association_correction_workflow_unavailable";
    public const string CaseResolutionUnavailable = "association_correction_case_resolution_unavailable";
    public const string AuditUnavailable = "association_correction_audit_unavailable";
    public const string StoreUnavailable = "association_correction_store_unavailable";

    /// <summary>An activity execution lease expired before the owner confirmed its effect.</summary>
    public const string LeaseExpired = "association_correction_lease_expired";

    /// <summary>An always-terminal or stricter-profile non-retryable owner/workflow fault occurred.</summary>
    public const string PermanentFailure = "association_correction_permanent_failure";
}
