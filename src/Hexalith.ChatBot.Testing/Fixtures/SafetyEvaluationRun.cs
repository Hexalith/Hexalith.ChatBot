namespace Hexalith.ChatBot.Testing.Fixtures;

/// <summary>One run's metadata and capture inventory at the redaction boundary.</summary>
/// <param name="Provenance">Exact run inputs and wall-clock interval.</param>
/// <param name="Result">Closed result (passed or failed).</param>
/// <param name="ObservationSha256">Digest of independently comparable normalized observations.</param>
/// <param name="ExecutableCases">Number of executable expectations exercised.</param>
/// <param name="ContractOnlyCases">Number of non-executed contract-only rows.</param>
/// <param name="Artifacts">Complete inventory, with an explicit null for each disabled capture.</param>
internal sealed record SafetyEvaluationRun(
    SafetyEvaluationProvenance Provenance, string Result, string ObservationSha256, int ExecutableCases,
    int ContractOnlyCases, IReadOnlyDictionary<string, byte[]?> Artifacts);
