namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>
/// Tenant-partitioned, metadata-only dead-letter record for an exhausted or permanently failed
/// correction-propagation workflow. Dead-letter entries are projections of terminal/exhausted state
/// and can never authorize automatic continuation or another attempt.
/// </summary>
/// <param name="TenantId">Trusted tenant partition owning the dead-letter record.</param>
/// <param name="AssociationId">Association workflow identifier.</param>
/// <param name="CorrectionId">Immutable correction generation identifier.</param>
/// <param name="WorkflowInstanceId">Deterministic hosted workflow instance identifier.</param>
/// <param name="OperationId">Original correction operation identifier.</param>
/// <param name="CorrelationId">Correlation identifier carried across workflow and audit boundaries.</param>
/// <param name="RetryProfileVersion">Approved Retry Profile version governing this execution.</param>
/// <param name="AttemptCount">Total attempts recorded before dead-lettering.</param>
/// <param name="TerminalReasonCode">Bounded safe reason code explaining exhaustion or non-retryable failure.</param>
/// <param name="RemainingStoreKeys">Frozen manifest store keys still unconfirmed at dead-letter time.</param>
/// <param name="OwnerRole">Accountable operations owner role.</param>
/// <param name="NextSafeAction">Next safe human/operator action.</param>
/// <param name="ManualRecoveryCommand">Declared manual recovery command name.</param>
/// <param name="RecordedAtUtc">UTC timestamp when the dead-letter entry was recorded.</param>
internal sealed record CorrectionPropagationDeadLetterEntry(
    string TenantId,
    string AssociationId,
    string CorrectionId,
    string WorkflowInstanceId,
    string OperationId,
    string CorrelationId,
    string RetryProfileVersion,
    int AttemptCount,
    string TerminalReasonCode,
    IReadOnlyList<string> RemainingStoreKeys,
    string OwnerRole,
    string NextSafeAction,
    string ManualRecoveryCommand,
    DateTimeOffset RecordedAtUtc)
{
    /// <summary>Builds the tenant-partitioned state-store key for one dead-lettered workflow.</summary>
    /// <param name="tenantId">Trusted tenant identifier.</param>
    /// <param name="workflowInstanceId">Deterministic workflow instance identifier.</param>
    /// <returns>The tenant-qualified key.</returns>
    public static string KeyFor(string tenantId, string workflowInstanceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(workflowInstanceId);
        return $"tenant:{Uri.EscapeDataString(tenantId)}:correction-propagation:dead-letter:{Uri.EscapeDataString(workflowInstanceId)}";
    }

    /// <summary>Builds the tenant-partitioned index key listing dead-lettered workflow keys for a tenant.</summary>
    /// <param name="tenantId">Trusted tenant identifier.</param>
    /// <returns>The tenant-qualified index key.</returns>
    public static string IndexKeyFor(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return $"tenant:{Uri.EscapeDataString(tenantId)}:correction-propagation:dead-letter-index";
    }
}
