using System.Globalization;

using Hexalith.ChatBot.IntegrationTests.Recovery;
using Hexalith.ChatBot.Server.Audit;

using Shouldly;

namespace Hexalith.ChatBot.RecoveryGate.Tests;

/// <summary>Qualifies the exported weekly recovery bundle in a fresh process.</summary>
public sealed class RetainedRecoveryGateTests
{
    private const string EvidenceDirectoryVariable = "HEXALITH_CHATBOT_RECOVERY_EVIDENCE_DIR";

    /// <summary>Judges the retained bundle in the separate nightly gate process.</summary>
    [Fact]
    public async Task RetainedLiveRecoveryEvidenceShouldPassTheReleaseGateOutOfProcess()
    {
        string? artifactRoot = Environment.GetEnvironmentVariable(EvidenceDirectoryVariable);
        if (string.IsNullOrWhiteSpace(artifactRoot))
        {
            throw new InvalidOperationException($"{EvidenceDirectoryVariable} is required for recovery evidence replay.");
        }

        LiveRecoveryValidationGatePolicy policy = LiveRecoveryValidationGatePolicy.ForRelease(
            ReadGateSetting("HEXALITH_CHATBOT_RECOVERY_EXPECTED_DATASETS").Split(',', StringSplitOptions.TrimEntries),
            targetDeviationsBlockRelease: true,
            RecoveryValidationEvidenceManifest.LiveDriverMode,
            TimeSpan.FromHours(ReadGateNumber("HEXALITH_CHATBOT_RECOVERY_MAX_EVIDENCE_AGE_HOURS")),
            expectedDatasetVersion: ReadGateSetting("HEXALITH_CHATBOT_RECOVERY_EXPECTED_DATASET_VERSION"),
            minimumDatasetVolume: ReadGateNumber("HEXALITH_CHATBOT_RECOVERY_MINIMUM_DATASET_VOLUME"),
            maximumMeasurableRecoveryCeilingSeconds: ReadGateNumber("HEXALITH_CHATBOT_RECOVERY_MAX_MEASURABLE_CEILING_SECONDS"),
            requiredRepositoryCommit: ReadGateSetting("HEXALITH_CHATBOT_RECOVERY_REQUIRED_COMMIT"));

        LiveRecoveryValidationEvidenceGateDecision decision = await LiveRecoveryEvidenceGateReplayTests.ReplayRetainedArtifactAsync(
            artifactRoot, policy, TestContext.Current.CancellationToken).ConfigureAwait(true);
        foreach (string limitation in decision.ClaimLimitationReasons)
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"claim limitation: {limitation}");
        }

        decision.IsStopShip.ShouldBeFalse(
            $"The recovery evidence gate rejected the retained evidence: {string.Join(", ", decision.StopShipReasons)}.");
    }

    private static string ReadGateSetting(string name)
    {
        string? value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"{name} is required for recovery evidence replay.")
            : value;
    }

    private static int ReadGateNumber(string name)
        => int.TryParse(ReadGateSetting(name), NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value > 0
            ? value
            : throw new InvalidOperationException($"{name} must be a positive integer for recovery evidence replay.");
}
