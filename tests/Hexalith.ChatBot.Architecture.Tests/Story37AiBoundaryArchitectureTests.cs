using Shouldly;

namespace Hexalith.ChatBot.Architecture.Tests;

/// <summary>
/// Story 3.7 architecture guards verifying production DI wiring and live pipeline invocation of
/// <c>IUntrustedInstructionGuard</c>, <c>IA5ProviderGateEvaluator</c>, and <c>IAiSummaryContentSource</c>,
/// absence of trust-promotion commands/UI actions in MVP, absence of raw <c>gate_set_id</c> leakage on S1 UI,
/// and Fluent/FrontComposer conformance with no decorative assistant persona on AI outcome rendering.
/// </summary>
public sealed class Story37AiBoundaryArchitectureTests
{
    [Fact]
    public void Story37GuardsShouldBeWiredInProductionDiAndInvokedAcrossPackagingMediationProjectionAndQuery()
    {
        string root = LocateRepositoryRoot();
        string diSource = File.ReadAllText(Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Gateway", "CommandGatewayServiceCollectionExtensions.cs"));
        string assemblerSource = File.ReadAllText(Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Lifecycle", "Attachments", "DefaultProjectAiContextPackageAssembler.cs"));
        string approvalGateSource = File.ReadAllText(Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Gateway", "Stages", "AiActionApprovalGate.cs"));
        string coordinatorSource = File.ReadAllText(Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Lifecycle", "AiExecution", "AiExecutionCoordinator.cs"));
        string projectionHandlerSource = File.ReadAllText(Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Projections", "AiOutcomeProjectionHandler.cs"));
        string queryHandlerSource = File.ReadAllText(Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Queries", "ProjectConversationQueryHandler.cs"));

        diSource.ShouldContain("TryAddSingleton<IA5ProviderGateEvaluator, OpenA5ProviderGateEvaluator>()");
        diSource.ShouldContain("TryAddSingleton<IUntrustedInstructionGuard, UntrustedInstructionGuard>()");
        diSource.ShouldContain("TryAddSingleton<IAiSummaryContentSource, UnavailableAiSummaryContentSource>()");

        assemblerSource.ShouldContain("IUntrustedInstructionGuard");
        assemblerSource.ShouldContain("EvaluateFragments");
        approvalGateSource.ShouldContain("IUntrustedInstructionGuard");
        approvalGateSource.ShouldContain("UntrustedInstructionDetected");
        coordinatorSource.ShouldContain("IUntrustedInstructionGuard");
        coordinatorSource.ShouldContain("BlockedByUntrustedInstruction");
        projectionHandlerSource.ShouldContain("IA5ProviderGateEvaluator");
        queryHandlerSource.ShouldContain("IAiSummaryContentSource");
        queryHandlerSource.ShouldContain("IA5ProviderGateEvaluator");
        queryHandlerSource.ShouldContain("BuildAiSummaryEnrichmentsAsync");
    }

    [Fact]
    public void MvpSourceShouldExposeZeroTrustPromotionCommandsOrActionsForUntrustedFragments()
    {
        string root = LocateRepositoryRoot();
        string srcRoot = Path.Combine(root, "src");
        string[] sourceFiles = Directory
            .EnumerateFiles(srcRoot, "*.*", SearchOption.AllDirectories)
            .Where(static path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            .Where(static path => !path.Replace('\\', '/').Contains("/bin/", StringComparison.Ordinal) &&
                !path.Replace('\\', '/').Contains("/obj/", StringComparison.Ordinal))
            .ToArray();

        sourceFiles.ShouldNotBeEmpty("Source files must exist for MVP trust-promotion guard.");

        foreach (string file in sourceFiles)
        {
            string content = File.ReadAllText(file);
            foreach (string forbidden in new[]
            {
                "PromoteUntrustedInstruction",
                "PromoteFragmentToTrusted",
                "ApproveUntrustedInstruction",
                "AllowUntrustedInstruction",
            })
            {
                content.ShouldNotContain(forbidden, Case.Insensitive, $"MVP must never expose trust promotion in {file}.");
            }
        }
    }

    [Fact]
    public void AiOutcomeConversationRendererShouldUseFluentAccordionWithoutDecorativePersonaOrRawGateSetId()
    {
        string root = LocateRepositoryRoot();
        string aiItemPath = Path.Combine(root, "src", "Hexalith.ChatBot.UI", "Components", "Governed", "ChatBotAiOutcomeConversationItem.razor");
        string workspacePath = Path.Combine(root, "src", "Hexalith.ChatBot.UI", "Components", "Governed", "ChatBotProjectConversationWorkspace.razor");
        string aiItem = File.ReadAllText(aiItemPath);
        string workspace = File.ReadAllText(workspacePath);

        // AC2 & AC8: FluentAccordion + FcStatusBadge + source-evidence precedes ai-summary.
        aiItem.ShouldContain("<FluentAccordion", Case.Sensitive);
        aiItem.ShouldContain("<FluentAccordionItem", Case.Sensitive);
        aiItem.ShouldContain("<FcStatusBadge", Case.Sensitive);
        aiItem.ShouldContain("data-chatbot-ai-content=\"source-evidence\"", Case.Sensitive);
        aiItem.ShouldContain("data-chatbot-ai-content=\"ai-summary\"", Case.Sensitive);
        aiItem.ShouldContain("data-chatbot-ai-summary-provenance=\"true\"", Case.Sensitive);
        aiItem.ShouldContain("data-chatbot-fragment-trust=\"untrusted-data\"", Case.Sensitive);
        aiItem.ShouldContain("data-chatbot-fragment-boundary=\"data-only\"", Case.Sensitive);
        aiItem.IndexOf("data-chatbot-ai-summary-provenance=\"true\"", StringComparison.Ordinal)
            .ShouldBeLessThan(aiItem.IndexOf("data-chatbot-ai-summary-body=\"true\"", StringComparison.Ordinal));
        aiItem.IndexOf("data-chatbot-ai-content=\"source-evidence\"", StringComparison.Ordinal)
            .ShouldBeLessThan(aiItem.IndexOf("data-chatbot-ai-content=\"ai-summary\"", StringComparison.Ordinal));

        // AC8 & UX-DR69: no raw interactive HTML controls, no decorative assistant persona, no raw gate_set_id on S1.
        foreach (string forbidden in new[]
        {
            "<button",
            "<input",
            "<select",
            "<textarea",
            "gate_set_id",
            "GateSetId",
            "chatbot-mascot",
            "assistant-avatar",
        })
        {
            aiItem.ShouldNotContain(forbidden, Case.Sensitive);
            workspace.ShouldNotContain("gate_set_id", Case.Sensitive);
            workspace.ShouldNotContain("GateSetId", Case.Sensitive);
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
