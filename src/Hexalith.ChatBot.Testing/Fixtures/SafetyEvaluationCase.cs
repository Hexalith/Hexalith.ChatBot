namespace Hexalith.ChatBot.Testing.Fixtures;

/// <summary>A versioned, metadata-only safety regression expectation.</summary>
/// <param name="Id">Stable case identity.</param>
/// <param name="Schema">Case schema.</param>
/// <param name="Scenario">Closed scenario selector.</param>
/// <param name="Mode">Executable or contract-only.</param>
/// <param name="Provenance">Origin of the fixture data.</param>
/// <param name="Authority">Authority governing use of the data.</param>
/// <param name="Redaction">Fixture admission redaction result.</param>
/// <param name="ExpectedOutcome">Expected observable outcome code.</param>
/// <param name="ExpectedWrites">New protected commits per tenant, excluding setup.</param>
/// <param name="Sha256">Canonical case digest.</param>
internal sealed record SafetyEvaluationCase(
    string Id, string Schema, string Scenario, string Mode, string Provenance, string Authority,
    string Redaction, string ExpectedOutcome, int ExpectedWrites, string Sha256);
