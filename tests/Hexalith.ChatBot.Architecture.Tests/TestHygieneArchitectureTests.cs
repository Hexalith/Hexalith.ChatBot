using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Shouldly;

namespace Hexalith.ChatBot.Architecture.Tests;

/// <summary>
/// Guards Epic 2+ test hygiene by blocking new inline-HTML E2E stubs and silent browser-skip fallbacks.
/// </summary>
public static class TestHygieneArchitectureTests
{
    /// <summary>
    /// Shrink-only legacy allowlist for pre-Epic-2 E2E files that still use static SetContentAsync
    /// fixtures or WithoutBrowser/PlaywrightException fallbacks. Never add entries; remove entries as files migrate to LiveChatBotUiHost.
    /// </summary>
    private static readonly HashSet<string> LegacyStaticE2EAllowlist = new(StringComparer.Ordinal)
    {
        "AiActorDisableRecoveryE2ETests.cs",
        "CommandCapabilityQuarantineE2ETests.cs",
        "ComplianceAdministrationE2ETests.cs",
        "EscalationPolicyEditorE2ETests.cs",
        "FrontComposerShellIntegrationE2ETests.cs",
        "GovernedOperationsVisualFoundationE2ETests.cs",
        "NotificationRoutingEditorE2ETests.cs",
        "OperationalDashboardsAccessibilityE2ETests.cs",
        "OperationalDashboardsDegradedSurfaceE2ETests.cs",
        "OperationalDashboardsPublishedSlosE2ETests.cs",
        "OutboundChannelQuarantineE2ETests.cs",
        "OutboundChannelRateLimitE2ETests.cs",
        "ProjectConversationE2ETests.cs",
        "ProjectWorkspaceE2ETests.cs",
        "TenantPolicyEditorE2ETests.cs",
    };

    /// <summary>
    /// Ensures no new UI E2E test uses Page.SetContentAsync inline HTML stubs or silent WithoutBrowser/PlaywrightException fallbacks,
    /// and ensures the shrink-only legacy allowlist does not retain already-migrated files.
    /// </summary>
    [Fact]
    public static void UiE2ETestsShouldNotAddStaticHtmlStubsOrSwallowedBrowserFallbacks()
    {
        string root = RepositoryRoot();
        string e2eRoot = Path.Combine(root, "tests", "Hexalith.ChatBot.UI.E2E.Tests");
        string[] files = Directory
            .EnumerateFiles(e2eRoot, "*.cs", SearchOption.AllDirectories)
            .Where(static path => !IsBuildOutput(path))
            .Order(StringComparer.Ordinal)
            .ToArray();

        files.ShouldNotBeEmpty("the E2E hygiene guard must scan the real UI.E2E.Tests tree");

        List<string> violations = [];
        HashSet<string> matchedAllowlist = new(StringComparer.Ordinal);
        CSharpParseOptions parseOptions = new(LanguageVersion.CSharp14);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        foreach (string file in files)
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText(
                File.ReadAllText(file),
                parseOptions,
                file,
                cancellationToken: cancellationToken);
            CompilationUnitSyntax rootNode = tree.GetCompilationUnitRoot(cancellationToken);

            bool usesSetContent = rootNode.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Any(static invocation => invocation.Expression is MemberAccessExpressionSyntax member
                    && string.Equals(member.Name.Identifier.ValueText, "SetContentAsync", StringComparison.Ordinal));

            bool usesWithoutBrowser = rootNode.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Any(static method => method.Identifier.ValueText.Contains("WithoutBrowser", StringComparison.Ordinal))
                || rootNode.DescendantNodes()
                    .OfType<IdentifierNameSyntax>()
                    .Any(static identifier => identifier.Identifier.ValueText.Contains("WithoutBrowser", StringComparison.Ordinal));

            bool swallowsPlaywrightException = rootNode.DescendantNodes()
                .OfType<CatchClauseSyntax>()
                .Any(static clause => clause.Declaration?.Type.ToString() is { } typeName
                    && (string.Equals(typeName, "PlaywrightException", StringComparison.Ordinal)
                        || typeName.EndsWith(".PlaywrightException", StringComparison.Ordinal)));

            bool hasLegacyPattern = usesSetContent || usesWithoutBrowser || swallowsPlaywrightException;
            string fileName = Path.GetFileName(file);

            if (LegacyStaticE2EAllowlist.Contains(fileName))
            {
                if (hasLegacyPattern)
                {
                    _ = matchedAllowlist.Add(fileName);
                }

                continue;
            }

            if (usesSetContent)
            {
                violations.Add($"{Path.GetRelativePath(root, file)}: invokes SetContentAsync inline HTML stub instead of LiveChatBotUiHost");
            }

            if (usesWithoutBrowser || swallowsPlaywrightException)
            {
                violations.Add($"{Path.GetRelativePath(root, file)}: contains silent WithoutBrowser or swallowed PlaywrightException fallback");
            }
        }

        string[] staleAllowlist = LegacyStaticE2EAllowlist
            .Where(name => !matchedAllowlist.Contains(name))
            .Order(StringComparer.Ordinal)
            .ToArray();

        violations.ShouldBeEmpty();
        staleAllowlist.ShouldBeEmpty("remove migrated files from LegacyStaticE2EAllowlist so the allowlist stays strictly shrink-only");
    }

    private static bool IsBuildOutput(string path)
        => path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Hexalith.ChatBot.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
