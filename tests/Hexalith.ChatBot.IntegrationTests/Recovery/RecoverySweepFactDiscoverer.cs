using Xunit.Sdk;
using Xunit.v3;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

/// <summary>Discovers one recovery sweep under the test identity expected by its producer.</summary>
internal sealed class RecoverySweepFactDiscoverer : FactDiscoverer
{
    /// <inheritdoc />
    public override ValueTask<IReadOnlyCollection<IXunitTestCase>> Discover(
        ITestFrameworkDiscoveryOptions discoveryOptions,
        IXunitTestMethod testMethod,
        IFactAttribute factAttribute)
    {
        ArgumentNullException.ThrowIfNull(testMethod);
        string? artifact = Environment.GetEnvironmentVariable(LiveRecoverySweep.EvidenceArtifactVariable)?.Trim();

        // The hosted -method filters are case-insensitive. Discover only the producer's alias
        // so its results contain one actual sweep under the expected fully qualified name.
        Type selectedClass = artifact is "live-recovery-validation-evidence" or "release-live-recovery-validation-evidence"
            ? typeof(LiveContinuityAspireE2ETests)
            : typeof(LiveContinuityAspireE2eTests);
        return testMethod.TestClass.Class == selectedClass
            ? base.Discover(discoveryOptions, testMethod, factAttribute)
            : ValueTask.FromResult<IReadOnlyCollection<IXunitTestCase>>([]);
    }
}
