namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>Independent committed collections published together by the isolated fixture.</summary>
/// <param name="Events">Events in commit order.</param>
/// <param name="Outcomes">Lifetime committed outcomes.</param>
/// <param name="Policies">Applied policy references by tenant and operation.</param>
/// <param name="Approvals">Applied approval references or inapplicability by tenant and operation.</param>
/// <param name="Audits">Canonical envelopes in commit order.</param>
internal sealed record SyntheticAtomicSnapshot(
    SyntheticAtomicEvent[] Events,
    SyntheticAtomicTerminalOutcome[] Outcomes,
    Dictionary<string, string> Policies,
    Dictionary<string, SyntheticAtomicEvidence> Approvals,
    SyntheticAtomicEnvelope[] Audits);
