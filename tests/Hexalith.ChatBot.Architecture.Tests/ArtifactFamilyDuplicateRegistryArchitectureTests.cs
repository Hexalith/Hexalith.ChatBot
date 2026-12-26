using System.Reflection;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Recovery;

using Shouldly;

namespace Hexalith.ChatBot.Architecture.Tests;

/// <summary>
/// Non-vacuous architecture and duplicate-registry guards for Story 2.13 AC7 and Retry Profile v1 conformance.
/// Every concrete contract that consumes a mailbox source or association outcome must register stable identity,
/// semantic equivalence, duplicate suppression, transition, retry/successor behavior, and a verifiable end-state
/// test before activation.
/// </summary>
public sealed class ArtifactFamilyDuplicateRegistryArchitectureTests
{
    private static readonly HashSet<string> MailboxOrAssociationConsumerPropertyNames = new(StringComparer.Ordinal)
    {
        "IntakeId",
        "SourceIntakeId",
        "AssociationId",
        "PredecessorAssociationId",
        "SuccessorAssociationId",
        "SourceMessageId",
        "MessageId",
        "DraftId",
        "FailedEventId",
    };

    [Fact]
    public void EveryMailboxSourceAndAssociationOutcomeConsumerMustBeRegisteredInArtifactFamilyDuplicateRegistry()
    {
        string[] discoveredConsumers = DiscoverMailboxOrAssociationConsumerCommands();
        discoveredConsumers.ShouldNotBeEmpty();

        IReadOnlyList<string> violations = ArtifactFamilyDuplicateRegistry.Validate(
            ArtifactFamilyDuplicateRegistry.Families,
            discoveredConsumers);

        violations.ShouldBeEmpty();
    }

    [Fact]
    public void EveryRegisteredFamilyMustDeclareAllSixRequiredContractsAndPointToARealEndStateTestMethod()
    {
        string repoRoot = LocateRepositoryRoot();
        string serverTestsRoot = Path.Combine(repoRoot, "tests", "Hexalith.ChatBot.Server.Tests");
        string[] serverTestSources = Directory.GetFiles(serverTestsRoot, "*.cs", SearchOption.AllDirectories);

        ArtifactFamilyDuplicateRegistry.Families.Count.ShouldBeGreaterThanOrEqualTo(9);

        foreach (ArtifactFamilyDuplicateRegistration family in ArtifactFamilyDuplicateRegistry.Families)
        {
            family.IsActivated.ShouldBeTrue(family.FamilyId);
            family.StableIdentityFormula.ShouldNotBeNullOrWhiteSpace(family.FamilyId);
            family.SemanticEquivalenceRule.ShouldNotBeNullOrWhiteSpace(family.FamilyId);
            family.DuplicateSuppressionRule.ShouldNotBeNullOrWhiteSpace(family.FamilyId);
            family.TransitionContract.ShouldNotBeNullOrWhiteSpace(family.FamilyId);
            family.RetryOrSuccessorBehavior.ShouldNotBeNullOrWhiteSpace(family.FamilyId);
            family.EndStateAssertionTest.ShouldNotBeNullOrWhiteSpace(family.FamilyId);

            int lastDot = family.EndStateAssertionTest.LastIndexOf('.');
            lastDot.ShouldBeGreaterThan(0, $"Expected TypeName.MethodName for '{family.FamilyId}'.");
            string methodName = family.EndStateAssertionTest[(lastDot + 1)..];
            string typeSegment = family.EndStateAssertionTest[..lastDot];
            string simpleTypeName = typeSegment[(typeSegment.LastIndexOf('.') + 1)..];

            bool verifiedMethod = serverTestSources.Any(file =>
            {
                string content = File.ReadAllText(file);
                if (!content.Contains($"class {simpleTypeName}", StringComparison.Ordinal))
                {
                    return false;
                }

                string? body = ExtractTestMethodBody(content, methodName);
                if (string.IsNullOrWhiteSpace(body))
                {
                    return false;
                }

                bool hasAssertions = body.Contains(".Should", StringComparison.Ordinal);
                bool referencesConsumerContract = family.ConsumerContractTypeNames
                    .Any(contract => body.Contains(contract, StringComparison.Ordinal));
                return hasAssertions && referencesConsumerContract;
            });
            verifiedMethod.ShouldBeTrue(
                $"Registered end-state assertion '{family.EndStateAssertionTest}' for family '{family.FamilyId}' must be a real [Fact]/[Theory] method in Server tests with assertions referencing at least one registered consumer contract ({string.Join(", ", family.ConsumerContractTypeNames)}).");
        }
    }

    private static string? ExtractTestMethodBody(string content, string methodName)
    {
        string token = $" {methodName}(";
        int signatureIndex = content.IndexOf(token, StringComparison.Ordinal);
        while (signatureIndex >= 0)
        {
            int headerStart = Math.Max(0, signatureIndex - 200);
            string preceding = content[headerStart..signatureIndex];
            bool isFactOrTheory = preceding.Contains("[Fact", StringComparison.Ordinal) ||
                preceding.Contains("[Theory", StringComparison.Ordinal);
            if (isFactOrTheory)
            {
                int openBrace = content.IndexOf('{', signatureIndex);
                if (openBrace < 0)
                {
                    return null;
                }

                int depth = 0;
                for (int i = openBrace; i < content.Length; i++)
                {
                    if (content[i] == '{')
                    {
                        depth++;
                    }
                    else if (content[i] == '}')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            return content[openBrace..(i + 1)];
                        }
                    }
                }
            }

            signatureIndex = content.IndexOf(token, signatureIndex + token.Length, StringComparison.Ordinal);
        }

        return null;
    }

    [Fact]
    public void UnregisteredMailboxOrAssociationConsumerMustFailNonVacuousRegistryCheck()
    {
        string[] discoveredWithNewConsumer =
        [
            .. DiscoverMailboxOrAssociationConsumerCommands(),
            "CreateProjectBriefFromEmail",
        ];

        IReadOnlyList<string> violations = ArtifactFamilyDuplicateRegistry.Validate(
            ArtifactFamilyDuplicateRegistry.Families,
            discoveredWithNewConsumer);

        violations.ShouldContain(v => v.Contains("CreateProjectBriefFromEmail", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("identity")]
    [InlineData("equivalence")]
    [InlineData("duplicate")]
    [InlineData("transition")]
    [InlineData("retry")]
    [InlineData("end-state")]
    [InlineData("inactive")]
    public void IncompleteOrInactiveArtifactFamilyRegistrationMustFailValidation(string missingDimension)
    {
        ArtifactFamilyDuplicateRegistration baseline = ArtifactFamilyDuplicateRegistry.Families[0];
        ArtifactFamilyDuplicateRegistration mutated = missingDimension switch
        {
            "identity" => baseline with { StableIdentityFormula = " " },
            "equivalence" => baseline with { SemanticEquivalenceRule = string.Empty },
            "duplicate" => baseline with { DuplicateSuppressionRule = " " },
            "transition" => baseline with { TransitionContract = string.Empty },
            "retry" => baseline with { RetryOrSuccessorBehavior = " " },
            "end-state" => baseline with { EndStateAssertionTest = string.Empty },
            "inactive" => baseline with { IsActivated = false },
            _ => throw new ArgumentOutOfRangeException(nameof(missingDimension)),
        };

        ArtifactFamilyDuplicateRegistration[] candidateSet =
        [
            mutated,
            .. ArtifactFamilyDuplicateRegistry.Families.Skip(1),
        ];

        IReadOnlyList<string> violations = ArtifactFamilyDuplicateRegistry.Validate(
            candidateSet,
            DiscoverMailboxOrAssociationConsumerCommands());

        violations.ShouldNotBeEmpty($"Missing '{missingDimension}' must fail registry validation.");
    }

    [Fact]
    public void RetryProfileCatalogShouldConformToAddendumV1AcrossAllFiveRecoveryFamilies()
    {
        RetryProfileSpecification intake = RetryProfileCatalog.GetBaseline(RecoveryOperationFamily.MailboxIntake);
        intake.Version.ShouldBe(RetryProfileCatalog.VersionV1);
        intake.MaxAutomaticRetries.ShouldBe(8);
        intake.InitialBackoff.ShouldBe(TimeSpan.FromSeconds(5));
        intake.MaxBackoff.ShouldBe(TimeSpan.FromMinutes(15));
        intake.OwnerRole.ShouldBe("operations-admin");
        intake.ManualRecoveryCommand.ShouldBe(nameof(RetryMailboxIntake));

        RetryProfileSpecification association = RetryProfileCatalog.GetBaseline(RecoveryOperationFamily.AssociationEvaluation);
        association.MaxAutomaticRetries.ShouldBe(3);
        association.InitialBackoff.ShouldBe(TimeSpan.FromSeconds(2));
        association.MaxBackoff.ShouldBe(TimeSpan.FromMinutes(2));
        association.OwnerRole.ShouldBe("project-admin");
        association.ManualRecoveryCommand.ShouldBe(nameof(ReprocessEmailAssociation));

        RetryProfileSpecification participant = RetryProfileCatalog.GetBaseline(RecoveryOperationFamily.ParticipantResolution);
        participant.MaxAutomaticRetries.ShouldBe(3);
        participant.InitialBackoff.ShouldBe(TimeSpan.FromSeconds(2));
        participant.MaxBackoff.ShouldBe(TimeSpan.FromMinutes(2));
        participant.OwnerRole.ShouldBe("project-admin");
        participant.ManualRecoveryCommand.ShouldBe(nameof(ResumeParticipantResolutionReview));

        RetryProfileSpecification projection = RetryProfileCatalog.GetBaseline(RecoveryOperationFamily.Projection);
        projection.MaxAutomaticRetries.ShouldBe(20);
        projection.InitialBackoff.ShouldBe(TimeSpan.FromSeconds(5));
        projection.MaxBackoff.ShouldBe(TimeSpan.FromMinutes(5));
        projection.OwnerRole.ShouldBe("operations-admin");

        RetryProfileSpecification correction = RetryProfileCatalog.GetBaseline(RecoveryOperationFamily.CorrectionPropagation);
        correction.MaxAutomaticRetries.ShouldBe(4);
        correction.InitialBackoff.ShouldBe(TimeSpan.FromSeconds(2));
        correction.MaxBackoff.ShouldBe(TimeSpan.FromMinutes(2));

        // Relaxing ceilings, relaxing caps, or unapproved versions must fail closed.
        Should.Throw<InvalidOperationException>(() => RetryProfileCatalog.CreateValidatedOverride(
            RecoveryOperationFamily.MailboxIntake, RetryProfileCatalog.VersionV1, maxAutomaticRetries: 9));
        Should.Throw<InvalidOperationException>(() => RetryProfileCatalog.CreateValidatedOverride(
            RecoveryOperationFamily.AssociationEvaluation, RetryProfileCatalog.VersionV1, maxBackoff: TimeSpan.FromMinutes(5)));
        Should.Throw<InvalidOperationException>(() => RetryProfileCatalog.CreateValidatedOverride(
            RecoveryOperationFamily.MailboxIntake, "retry-profile.v2"));

        // Stricter overrides succeed and downgrade retryable reasons to terminal.
        RetryProfileSpecification stricter = RetryProfileCatalog.CreateValidatedOverride(
            RecoveryOperationFamily.MailboxIntake,
            RetryProfileCatalog.VersionV1,
            maxAutomaticRetries: 2,
            maxBackoff: TimeSpan.FromMinutes(1),
            additionalTerminalReasons: ["graph_partial_access"]);
        stricter.MaxAutomaticRetries.ShouldBe(2);
        stricter.AlwaysTerminalReasonCodes.Contains("graph_partial_access").ShouldBeTrue();
        stricter.RetryableReasonCodes.Contains("graph_partial_access").ShouldBeFalse();
    }

    private static string[] DiscoverMailboxOrAssociationConsumerCommands()
        => typeof(IChatBotCommand).Assembly
            .GetTypes()
            .Where(static type => typeof(IChatBotCommand).IsAssignableFrom(type) && type.IsClass && !type.IsAbstract)
            .Where(static type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Any(property => MailboxOrAssociationConsumerPropertyNames.Contains(property.Name)))
            .Select(static type => type.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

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
