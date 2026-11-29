namespace Hexalith.ChatBot.IntegrationTests.Recovery;

/// <summary>Preserves the scheduled and release producers' recovery test identity.</summary>
[Trait("Category", "E2E")]
[Collection(RealmTemplateMutationCollection.Name)]
public sealed class LiveContinuityAspireE2ETests
{
    /// <summary>Runs the live continuity, projection-rebuild, and scoped-outage coordinators.</summary>
    [RecoverySweepFact]
    public Task LiveRecoveryValidationRunsAllThreeCoordinatorsAndPassesEvidenceGate()
        => new LiveRecoverySweep().RunAsync();
}
