namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Default fail-closed A5 gate evaluator reflecting the open A5 provider gate until an approved-current
/// immutable gate record is configured.
/// </summary>
internal sealed class OpenA5ProviderGateEvaluator : IA5ProviderGateEvaluator
{
    /// <summary>Shared default instance for fail-closed evaluation.</summary>
    public static OpenA5ProviderGateEvaluator Instance { get; } = new();

    /// <inheritdoc />
    public A5ProviderGateAssessment Evaluate(string tenantId, string projectId, DateTimeOffset nowUtc)
        => new(
            A5ProviderGateStatus.Open,
            "a5-gate-open",
            "security-architecture",
            nowUtc.ToUniversalTime());
}
