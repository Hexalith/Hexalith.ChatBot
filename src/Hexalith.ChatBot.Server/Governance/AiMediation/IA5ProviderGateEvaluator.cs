namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Evaluates the computed A5 live-AI provider release gate at use time so A5-blocked or fixture records
/// are never misrepresented as live production invocations.
/// </summary>
internal interface IA5ProviderGateEvaluator
{
    /// <summary>Computes the current A5 gate status for the specified tenant and project scope.</summary>
    /// <param name="tenantId">Trusted tenant identifier.</param>
    /// <param name="projectId">Authorized project identifier.</param>
    /// <param name="nowUtc">Deterministic evaluation timestamp in UTC.</param>
    /// <returns>The computed A5 gate assessment.</returns>
    A5ProviderGateAssessment Evaluate(string tenantId, string projectId, DateTimeOffset nowUtc);
}
