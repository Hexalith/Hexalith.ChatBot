using System.Diagnostics;
using System.Text.Json;

using Shouldly;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

/// <summary>Verifies compatibility selection through the xUnit runner's discovery entry point.</summary>
public sealed class RecoverySweepDiscoveryTests
{
    private const string CompletionMethod =
        "Hexalith.ChatBot.IntegrationTests.Recovery.LiveContinuityAspireE2eTests.LiveRecoveryValidationRunsAllThreeCoordinatorsAndPassesEvidenceGate";

    private const string ScheduledMethod =
        "Hexalith.ChatBot.IntegrationTests.Recovery.LiveContinuityAspireE2ETests.LiveRecoveryValidationRunsAllThreeCoordinatorsAndPassesEvidenceGate";

    /// <summary>Discovers a single sweep for the ordinary run and each hosted producer.</summary>
    /// <param name="artifact">The existing producer-specific artifact setting, if any.</param>
    /// <param name="filter">The hosted method filter, if any.</param>
    /// <param name="expectedMethod">The exact recovery test identity the runner should report.</param>
    [Theory]
    [InlineData(null, null, CompletionMethod)]
    [InlineData("completion-recovery-evidence", CompletionMethod, CompletionMethod)]
    [InlineData("live-recovery-validation-evidence", ScheduledMethod, ScheduledMethod)]
    [InlineData("release-live-recovery-validation-evidence", ScheduledMethod, ScheduledMethod)]
    public async Task RunnerDiscoversOneRecoverySweepAsync(string? artifact, string? filter, string expectedMethod)
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList = { typeof(RecoverySweepDiscoveryTests).Assembly.Location, "-list", "methods/json" },
        };
        start.Environment["HEXALITH_CHATBOT_TIER3"] = "1";
        if (artifact is null)
        {
            _ = start.Environment.Remove(LiveRecoverySweep.EvidenceArtifactVariable);
        }
        else
        {
            start.Environment[LiveRecoverySweep.EvidenceArtifactVariable] = artifact;
        }

        if (filter is not null)
        {
            start.ArgumentList.Add("-method");
            start.ArgumentList.Add(filter);
        }

        using Process process = Process.Start(start).ShouldNotBeNull();
        string result = await RecoveryRuntimeProcess
            .ReadOutputAsync(process, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        process.ExitCode.ShouldBe(0);
        string[] methods = JsonSerializer.Deserialize<string[]>(result).ShouldNotBeNull();
        methods.Where(static method => method is CompletionMethod or ScheduledMethod).ShouldBe([expectedMethod]);
    }
}
