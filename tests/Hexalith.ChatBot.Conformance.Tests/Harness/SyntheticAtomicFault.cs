namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>Injects a component outage or an interruption around the fixture's single visibility point.</summary>
internal enum SyntheticAtomicFault
{
    None,
    Event,
    Outcome,
    Policy,
    Approval,
    Audit,
    InterruptedCommit,
    LostAcknowledgement,
}
