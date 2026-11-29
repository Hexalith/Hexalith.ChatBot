namespace Hexalith.ChatBot.IntegrationTests.Recovery;

/// <summary>Preserves the hosted completion producer's recovery test identity.</summary>
[Trait("Category", "E2E")]
[Collection(RealmTemplateMutationCollection.Name)]
public sealed class LiveContinuityAspireE2eTests
{
    /// <summary>Runs the live continuity, projection-rebuild, and scoped-outage coordinators.</summary>
    [RecoverySweepFact]
    public Task LiveRecoveryValidationRunsAllThreeCoordinatorsAndPassesEvidenceGate()
        => new LiveRecoverySweep().RunAsync();
}
