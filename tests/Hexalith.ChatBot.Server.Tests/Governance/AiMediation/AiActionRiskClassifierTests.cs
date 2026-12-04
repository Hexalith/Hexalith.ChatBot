using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Governance.AiMediation;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Governance.AiMediation;

public sealed class AiActionRiskClassifierTests
{
    [Theory]
    [InlineData(AiActionRiskActionClass.ModifiesState)]
    [InlineData(AiActionRiskActionClass.ExposesFiles)]
    [InlineData(AiActionRiskActionClass.SendsExternal)]
    [InlineData(AiActionRiskActionClass.CreatesTasks)]
    [InlineData(AiActionRiskActionClass.InvokesTools)]
    [InlineData(AiActionRiskActionClass.ActsOnBehalf)]
    public void RiskyActionClassShouldRequireApproval(AiActionRiskActionClass actionClass)
    {
        AiActionRiskClassificationRecord result = AiActionRiskClassifier.Classify(Input(
            intendedCommandName: AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName,
            actionClasses: [actionClass],
            effectSurface: "read-only",
            tenantPolicyClassification: "low-risk",
            commandDefaultRisk: AiActionRiskClass.LowRisk));

        result.RiskClass.ShouldBe(AiActionRiskClass.ApprovalRequired);
        result.RiskActionClasses.ShouldBe([actionClass], ignoreOrder: false);
        result.ReasonCode.ShouldBe("risky_action_class");
        result.Rejected.ShouldBeFalse();
        result.IndeterminateReason.ShouldBeNull();
    }

    [Fact]
    public void KnownCommandMetadataShouldOverrideForgedLowRiskInputs()
    {
        AiActionCommandMetadata metadata = AiActionCommandMetadataProvider.TryGet(
            AiActionCommandMetadataProvider.AppendConversationMessageCommandName).ShouldNotBeNull();

        AiActionRiskClassificationRecord result = AiActionRiskClassifier.Classify(Input(
            intendedCommandName: metadata.CommandName,
            actionClasses: [],
            effectSurface: "read-only",
            tenantPolicyClassification: "low-risk",
            commandAllowlistVersion: "forged-allowlist",
            commandDefaultRisk: AiActionRiskClass.LowRisk));

        result.RiskClass.ShouldBe(AiActionRiskClass.ApprovalRequired);
        result.RiskActionClasses.ShouldHaveSingleItem().ShouldBe(AiActionRiskActionClass.ModifiesState);
        result.CommandAllowlistVersion.ShouldBe(metadata.CommandAllowlistVersion);
        result.CommandDefaultRisk.ShouldBe(metadata.CommandDefaultRisk);
        result.InputTuple.ActionClasses.ShouldHaveSingleItem().ShouldBe(AiActionRiskActionClass.ModifiesState);
        result.InputTuple.EffectSurface.ShouldBe(metadata.EffectSurface);
        result.InputTuple.TenantPolicyClassification.ShouldBe(metadata.TenantPolicyClassification);
        result.InputTuple.CommandAllowlistVersion.ShouldBe(metadata.CommandAllowlistVersion);
        result.InputTuple.CommandDefaultRisk.ShouldBe(metadata.CommandDefaultRisk);
    }

    [Fact]
    public void AppendConversationMessageM0MetadataShouldRequireApproval()
    {
        AiActionRiskClassificationRecord result = AiActionRiskClassifier.Classify(Input(
            intendedCommandName: AiActionCommandMetadataProvider.AppendConversationMessageCommandName));

        result.RiskClass.ShouldBe(AiActionRiskClass.ApprovalRequired);
        result.CommandAllowlistVersion.ShouldBe(AiActionCommandMetadataProvider.M0AllowlistVersion);
        result.CommandDefaultRisk.ShouldBe(AiActionRiskClass.ApprovalRequired);
        result.ReasonCode.ShouldBe("risky_action_class");
    }

    [Fact]
    public void ReadOnlyKnownAuthorizedTupleMayBeLowRisk()
    {
        AiActionRiskClassificationRecord result = AiActionRiskClassifier.Classify(Input(
            intendedCommandName: AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName,
            actionClasses: [],
            effectSurface: "read-only",
            tenantPolicyClassification: "low-risk",
            commandDefaultRisk: AiActionRiskClass.LowRisk));

        result.RiskClass.ShouldBe(AiActionRiskClass.LowRisk);
        result.RiskActionClasses.ShouldBeEmpty();
        result.ReasonCode.ShouldBe("low_risk_tuple");
    }

    [Fact]
    public void ReadOnlyCommandMetadataMustNotDowngradeAnApprovalRequiredPolicy()
    {
        AiActionRiskClassificationRecord result = AiActionRiskClassifier.Classify(Input(
            intendedCommandName: AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName,
            actionClasses: [],
            tenantPolicyClassification: "approval-required"));

        result.CommandDefaultRisk.ShouldBe(AiActionRiskClass.LowRisk);
        result.InputTuple.TenantPolicyClassification.ShouldBe("approval-required");
        result.RiskClass.ShouldBe(AiActionRiskClass.ApprovalRequired);
        result.ReasonCode.ShouldBe("tenant_policy_requires_approval");
        result.ClassifierVersion.ShouldBe("chatbot.ai-action-risk-classifier.m0.v3");
        result.IndeterminateReason.ShouldBeNull();
    }

    [Theory]
    [InlineData("project-reviewer")]
    [InlineData("Project-Contributor")]
    [InlineData("unlisted-authority")]
    public void UndeclaredRequesterAuthorityMustFailClosedForOtherwiseLowRiskRead(string authority)
    {
        AiActionRiskClassificationRecord result = AiActionRiskClassifier.Classify(Input(
            intendedCommandName: AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName,
            actionClasses: [],
            tenantPolicyClassification: "low-risk",
            requesterAuthorityClass: authority));

        result.RiskClass.ShouldBe(AiActionRiskClass.ApprovalRequired);
        result.IndeterminateReason.ShouldBe("undeclared_requester_authority");
        result.ReasonCode.ShouldBe("indeterminate_undeclared_requester_authority");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void MissingRequesterAuthorityMustFailClosedForOtherwiseLowRiskRead(string? authority)
    {
        AiActionRiskClassificationRecord result = AiActionRiskClassifier.Classify(Input(
            intendedCommandName: AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName,
            actionClasses: [],
            effectSurface: "read-only",
            tenantPolicyClassification: "low-risk",
            requesterAuthorityClass: authority,
            commandDefaultRisk: AiActionRiskClass.LowRisk));

        result.RiskClass.ShouldBe(AiActionRiskClass.ApprovalRequired);
        result.IndeterminateReason.ShouldBe("missing_requester_authority");
        result.ReasonCode.ShouldBe("indeterminate_missing_requester_authority");
        result.RiskActionClasses.ShouldBeEmpty();
        result.Rejected.ShouldBeFalse();
    }

    [Fact]
    public void MissingMetadataShouldFailClosedWithIndeterminateReason()
    {
        AiActionRiskClassificationRecord result = AiActionRiskClassifier.Classify(Input(
            intendedCommandName: "Project.UnknownCommand",
            effectSurface: null,
            tenantPolicyClassification: null,
            requesterAuthorityClass: null,
            commandAllowlistVersion: null,
            commandDefaultRisk: null));

        result.RiskClass.ShouldBe(AiActionRiskClass.ApprovalRequired);
        result.IndeterminateReason.ShouldBe("missing_effect_surface");
        result.Rejected.ShouldBeTrue();
        result.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.UnsupportedAction);
    }

    [Fact]
    public void MixedRequestShouldRequireApprovalAndOrderContributingClassesDeterministically()
    {
        AiActionRiskClassificationRecord result = AiActionRiskClassifier.Classify(Input(
            intendedCommandName: AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName,
            actionClasses:
            [
                AiActionRiskActionClass.ActsOnBehalf,
                AiActionRiskActionClass.InvokesTools,
                AiActionRiskActionClass.CreatesTasks,
                AiActionRiskActionClass.SendsExternal,
                AiActionRiskActionClass.ExposesFiles,
                AiActionRiskActionClass.ModifiesState,
            ],
            effectSurface: "read-only",
            tenantPolicyClassification: "low-risk",
            commandDefaultRisk: AiActionRiskClass.LowRisk));

        result.RiskClass.ShouldBe(AiActionRiskClass.ApprovalRequired);
        result.RiskActionClasses.ShouldBe(
            [
                AiActionRiskActionClass.ModifiesState,
                AiActionRiskActionClass.ExposesFiles,
                AiActionRiskActionClass.SendsExternal,
                AiActionRiskActionClass.CreatesTasks,
                AiActionRiskActionClass.InvokesTools,
                AiActionRiskActionClass.ActsOnBehalf,
            ],
            ignoreOrder: false);
        result.ReasonCode.ShouldBe("risky_action_class");
    }

    [Fact]
    public void UnknownActionClassShouldFailClosedWithoutSerializingInvalidEnumValues()
    {
        AiActionRiskClassificationRecord result = AiActionRiskClassifier.Classify(Input(
            intendedCommandName: AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName,
            actionClasses: [(AiActionRiskActionClass)999],
            effectSurface: "read-only",
            tenantPolicyClassification: "low-risk",
            commandDefaultRisk: AiActionRiskClass.LowRisk));

        result.RiskClass.ShouldBe(AiActionRiskClass.ApprovalRequired);
        result.RiskActionClasses.ShouldBeEmpty();
        result.IndeterminateReason.ShouldBe("unknown_action_class");
        result.ReasonCode.ShouldBe("indeterminate_unknown_action_class");

        // Unrelated metadata may legitimately contain the rejected ordinal's digits.
        result = result with { ProducedAtUtc = DateTimeOffset.Parse("2026-10-28T12:00:00.999Z", System.Globalization.CultureInfo.InvariantCulture) };
        string serialized = JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using JsonDocument document = JsonDocument.Parse(serialized);
        document.RootElement.GetProperty("riskActionClasses").GetArrayLength().ShouldBe(0);
        document.RootElement.GetProperty("inputTuple").GetProperty("actionClasses").GetArrayLength().ShouldBe(0);
        document.RootElement.GetProperty("indeterminateReason").GetString().ShouldBe("unknown_action_class");
        document.RootElement.GetProperty("riskClass").GetString().ShouldBe("approval-required");
    }

    [Theory]
    [InlineData("disallowed", "declared")]
    [InlineData("unsupported", "declared")]
    [InlineData("low-risk", "disallowed")]
    [InlineData("low-risk", "unsupported")]
    public void DisallowedMetadataShouldReturnRejectionWithoutInventingThirdRiskClass(string tenantPolicy, string allowlist)
    {
        AiActionRiskClassificationRecord result = AiActionRiskClassifier.Classify(Input(
            intendedCommandName: AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName,
            actionClasses: [],
            effectSurface: "read-only",
            tenantPolicyClassification: tenantPolicy,
            commandDefaultRisk: AiActionRiskClass.LowRisk) with { AllowlistMetadataState = allowlist });

        result.RiskClass.ShouldBe(AiActionRiskClass.ApprovalRequired);
        result.Rejected.ShouldBeTrue();
        result.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.UnsupportedAction);
        result.IndeterminateReason.ShouldBeNull();
        result.RiskActionClasses.ShouldBeEmpty();
        result.InputTuple.TenantPolicyClassification.ShouldBe(tenantPolicy);
        result.InputTuple.AllowlistMetadataState.ShouldBe(allowlist);
    }

    [Fact]
    public void ClassifierDisagreementEventShapeShouldBeMetadataOnly()
    {
        AiActionRiskClassificationRecord classification = AiActionRiskClassifier.Classify(Input(
            actionClasses: [AiActionRiskActionClass.CreatesTasks]));
        AiActionRiskClassifierDisagreementRecorded recorded = new(
            "ai-proposal:task-intent-001:transition-001",
            "reviewer-001",
            "override-to-approval-required",
            "reviewer-requested-calibration",
            classification.RiskClass,
            classification.ClassifierVersion,
            classification.InputTuple,
            classification.CorrelationId,
            classification.PolicySnapshotId,
            new DateTimeOffset(2026, 6, 1, 16, 45, 0, TimeSpan.Zero));

        recorded.RedactionState.ShouldBe("metadata_only");
        recorded.RetentionClass.ShouldBe("collaboration_input");
        recorded.SchemaVersion.ShouldBe("chatbot.ai-action-risk-classifier-disagreement.v1");

        string serialized = JsonSerializer.Serialize(recorded, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldContain("classifierVersion");
        serialized.ShouldContain("inputTuple");
        serialized.ShouldContain("classification");
        serialized.ShouldContain("reviewerDecision");
        serialized.ShouldContain("resolution");
        serialized.ShouldContain("proposalId");
        serialized.ShouldContain("correlationId");
        serialized.ShouldContain("policySnapshotId");
        serialized.ShouldNotContain("raw prompt", Case.Insensitive);
        serialized.ShouldNotContain("message body", Case.Insensitive);
        serialized.ShouldNotContain("provider payload", Case.Insensitive);
        serialized.ShouldNotContain("tool arguments", Case.Insensitive);
    }

    private static AiActionRiskInputTuple Input(
        string intendedCommandName = "Project.AppendConversationMessage",
        IReadOnlyList<AiActionRiskActionClass>? actionClasses = null,
        string? effectSurface = "project-conversation",
        string? tenantPolicyClassification = "approval-required",
        string? requesterAuthorityClass = "project-contributor",
        string? commandAllowlistVersion = "ai-action-command-allowlist.m0",
        AiActionRiskClass? commandDefaultRisk = AiActionRiskClass.ApprovalRequired)
        => new(
            intendedCommandName,
            actionClasses ?? [AiActionRiskActionClass.ModifiesState],
            effectSurface,
            tenantPolicyClassification,
            requesterAuthorityClass,
            "policy:tenant-alpha:ai-action-risk",
            commandAllowlistVersion,
            commandDefaultRisk,
            "declared",
            "authorized",
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");
}
