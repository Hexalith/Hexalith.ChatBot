using Hexalith.ChatBot.Contracts.Queries;

using Shouldly;

namespace Hexalith.ChatBot.Architecture.Tests;

/// <summary>
/// Story 3.6 AC2 &amp; ARCH-30 architecture checks proving TaskIntentDetector is independently versioned
/// and shares no score, threshold, model artifact, dependency, or implied disposition with AssociationScorer
/// or ActionRiskClassifier, and that the UI evidence review panel remains strictly read-only.
/// </summary>
public sealed class TaskIntentDetectorIsolationArchitectureTests
{
    [Fact]
    public void TaskIntentDetectorShouldBeIndependentOfAssociationScorerAndActionRiskClassifier()
    {
        string root = LocateRepositoryRoot();
        string intentDir = Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Governance", "IntentDetection");
        string associationDir = Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Association", "Scoring");
        string riskClassifierFile = Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Governance", "AiMediation", "AiActionRiskClassifier.cs");

        string[] intentFiles = Directory.GetFiles(intentDir, "*.cs", SearchOption.AllDirectories);
        string[] associationFiles = Directory.GetFiles(associationDir, "*.cs", SearchOption.AllDirectories);

        intentFiles.ShouldNotBeEmpty("TaskIntentDetector must own its own runtime source files.");
        associationFiles.ShouldNotBeEmpty("AssociationScorer must own its own runtime source files.");
        File.Exists(riskClassifierFile).ShouldBeTrue("AiActionRiskClassifier must exist.");

        string intentCombined = string.Join('\n', intentFiles.Select(File.ReadAllText));
        string associationCombined = string.Join('\n', associationFiles.Select(File.ReadAllText));
        string riskSource = File.ReadAllText(riskClassifierFile);

        // AC2: TaskIntentDetector must share zero types, namespaces, thresholds, or dispositions with association or action risk.
        foreach (string forbiddenInIntent in new[]
        {
            "Association.Scoring",
            "DeterministicAssociationScorer",
            "AssociationThresholdPolicySnapshot",
            "AssociationThresholdBand",
            "AssociationScoringInput",
            "AssociationScoringResult",
            "AiActionRiskClassifier",
            "AiActionRiskInputTuple",
            "AiActionRiskClass",
            "AiActionRiskActionClass",
            "RiskClass",
            "ProposeAIAction",
            "CaptureTaskIntent",
            "MarkTaskIntentDisposition",
            "IEventStoreGatewayClient",
        })
        {
            intentCombined.ShouldNotContain(forbiddenInIntent, Case.Sensitive);
        }

        // Reverse check: AssociationScorer and ActionRiskClassifier must not depend on TaskIntentDetector.
        associationCombined.ShouldNotContain("IntentDetection", Case.Sensitive);
        associationCombined.ShouldNotContain("TaskIntentDetector", Case.Sensitive);
        riskSource.ShouldNotContain("IntentDetection", Case.Sensitive);
        riskSource.ShouldNotContain("TaskIntentDetector", Case.Sensitive);

        // Distinct version identifiers across all three independently governed artifacts.
        intentCombined.ShouldContain("chatbot.task-intent-detector.m0.v1");
        intentCombined.ShouldContain("chatbot.task-intent-detector.artifact.m0.v1");
        intentCombined.ShouldContain("chatbot.task-intent-calibration.m0.v1");
        associationCombined.ShouldContain("association-deterministic.kernel.m0.v3");
        riskSource.ShouldContain("chatbot.ai-action-risk-classifier.m0.v3");

        // Calibration dataset exists as an offline artifact and is never referenced at runtime inside src/.
        string fixturePath = Path.Combine(root, "tests", "fixtures", "task-intent-detector-calibration-m0.v1.json");
        File.Exists(fixturePath).ShouldBeTrue("Offline synthetic A9a calibration fixture must exist.");
        intentCombined.ShouldNotContain("task-intent-detector-calibration-m0.v1.json");
    }

    [Fact]
    public void TaskIntentDetectorShouldBeWiredIntoProductionDiAndQueryPipelineWithoutImpliedRiskOrMutation()
    {
        string root = LocateRepositoryRoot();
        string diSource = File.ReadAllText(Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Gateway", "CommandGatewayServiceCollectionExtensions.cs"));
        string queryHandlerSource = File.ReadAllText(Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Queries", "ProjectConversationQueryHandler.cs"));
        string reviewPanelSource = File.ReadAllText(Path.Combine(root, "src", "Hexalith.ChatBot.UI", "Components", "Governed", "ChatBotIntentEvidenceReviewPanel.razor"));

        diSource.ShouldContain("TryAddSingleton<Governance.IntentDetection.ITaskIntentDetector, Governance.IntentDetection.TaskIntentDetector>()");
        queryHandlerSource.ShouldContain("ITaskIntentDetector? taskIntentDetector = null");

        // Classification DTO carries zero risk or approval fields.
        string[] propNames = typeof(ProjectConversationItemClassification)
            .GetProperties()
            .Select(static property => property.Name)
            .ToArray();
        propNames.ShouldNotContain("RiskClass");
        propNames.ShouldNotContain("AiRiskClass");
        propNames.ShouldNotContain("ApprovalStatus");
        propNames.ShouldNotContain("ThresholdBand");

        // AC5: Read-only intent evidence review panel cannot invoke proposal or mutation commands.
        reviewPanelSource.ShouldContain("data-chatbot-intent-evidence-panel=\"read-only\"");
        foreach (string forbiddenWriteToken in new[]
        {
            "ProposeAIAction",
            "CaptureTaskIntent",
            "MarkTaskIntentDisposition",
            "SubmitCommand",
            "IDispatcher",
            "OnTransitionSelected",
        })
        {
            reviewPanelSource.ShouldNotContain(forbiddenWriteToken, Case.Sensitive);
        }
    }

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Hexalith.ChatBot.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root unavailable.");
    }
}
