using System.Text.RegularExpressions;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Governance.AiMediation;

namespace Hexalith.ChatBot.Server.Projections;

internal static partial class AiOutcomeProjectionTranslator
{
    public const string AiOutcomeDomain = "ai-outcomes";

    public static AiOutcomeEventView? TryCreateView(
        PublishedAiOutcomeEvent published,
        IA5ProviderGateEvaluator? a5GateEvaluator = null)
    {
        ArgumentNullException.ThrowIfNull(published);
        if (!string.Equals(published.Domain, AiOutcomeDomain, StringComparison.Ordinal) ||
            !IsSafeMetadataToken(published.TenantId) ||
            !IsSafeMetadataToken(published.AggregateId) ||
            !IsSafeMetadataToken(published.ProjectId) ||
            !IsSafeMetadataToken(published.ActorId) ||
            !IsSafeActorType(published.ActorType) ||
            published.SourceVersion <= 0 ||
            published.OccurredAtUtc == default ||
            !IsSafeMetadataToken(published.CorrelationId) ||
            !HasStableOutcomeIdentity(published))
        {
            return null;
        }

        IReadOnlyList<ProjectConversationAiSourceFragment> immutableFragments =
            UntrustedInstructionGuard.Instance.EnforceImmutableFragmentBoundaries(published.SourceFragments);
        A5ProviderGateAssessment a5Assessment = (a5GateEvaluator ?? OpenA5ProviderGateEvaluator.Instance)
            .Evaluate(published.TenantId, published.ProjectId, published.OccurredAtUtc);
        AiInvocationOrigin resolvedInvocationOrigin = ResolveInvocationOrigin(
            published.InvocationOrigin,
            published.ProviderIdentifier,
            published.FailureCode,
            a5Assessment);
        AiSummaryCompletionState resolvedCompletionState = ResolveCompletionState(published, resolvedInvocationOrigin);
        AiOutcomeCategory resolvedCategory = ResolveOutcomeCategory(published);

        return new AiOutcomeEventView(
            published.TenantId,
            published.ProjectId,
            published.OutcomeKind,
            published.OutcomeStatus,
            published.OccurredAtUtc,
            published.SourceVersion,
            published.CorrelationId,
            published.ActorId,
            published.ActorType,
            SafeOptionalToken(published.ProposalId),
            SafeOptionalToken(published.RequestId),
            SafeOptionalToken(published.RequesterId),
            SafeOptionalToken(published.SourceConversationItemId),
            SafeOptionalToken(published.SourceMessageId),
            SafeOptionalToken(published.OperationId),
            published.RiskClass,
            SafeOptionalTokens(published.RiskActionClasses),
            SafeOptionalToken(published.PolicyReasonCode),
            SafeOptionalToken(published.ClassifierVersion),
            SafeOptionalToken(published.RiskInputTuple),
            SafeOptionalToken(published.RequesterAuthorityClass),
            SafeOptionalToken(published.IndeterminateReason),
            SafeOptionalToken(published.PolicySnapshotId),
            SafeOptionalToken(published.PolicySnapshotVisibility),
            SafeOptionalToken(published.ContextPackageId),
            SafeOptionalToken(published.ContextPackageVersion),
            SafeOptionalToken(published.ContextRedactionState),
            SafeOptionalTokens(published.AuthorizedContextReferences),
            SafeOptionalTokens(published.ExcludedContextReasons),
            SafeOptionalToken(published.GeneratedSummaryRedactionState),
            SafeOptionalToken(published.GeneratedContentVisibility),
            SafeOptionalToken(published.CommandName),
            SafeOptionalToken(published.CommandAllowlistVersion),
            SafeOptionalToken(published.ApprovalId),
            SafeOptionalToken(published.ApprovalStatus),
            SafeOptionalToken(published.ExecutionStatus),
            SafeOptionalToken(published.ExecutionOutcomeCode),
            SafeOptionalToken(published.AuditOperationId),
            SafeOptionalToken(published.AuditStatus),
            SafeOptionalToken(published.FailureCode),
            SafeOptionalToken(published.Retryability),
            SafeOptionalToken(published.SafeNextAction),
            SafeOptionalToken(published.SupersedesAiOutcomeId),
            SafeOptionalToken(published.SupersededByAiOutcomeId),
            published.AiResponseSequence is > 0 ? published.AiResponseSequence : null,
            SafeOptionalToken(published.AiResponseProgressState),
            SafeOptionalToken(published.AiResponseTerminalReason),
            SafeOptionalToken(published.AiResponseVisibilityState),
            published.AiResponseIsTerminal,
            SafeOptionalToken(published.RedactionState) ?? ChatBotDetailVisibility.MetadataOnly,
            SafeOptionalToken(published.RetentionClass) ?? "collaboration_input")
        {
            ProviderIdentifier = SafeOptionalToken(published.ProviderIdentifier),
            ModelIdentifier = SafeOptionalToken(published.ModelIdentifier),
            ModelVersion = SafeOptionalToken(published.ModelVersion),
            GeneratedAtUtc = published.GeneratedAtUtc?.ToUniversalTime() ?? published.OccurredAtUtc.ToUniversalTime(),
            SourceFragments = immutableFragments.Count > 0 ? immutableFragments : null,
            PolicyVersion = ResolveAuthorizedPolicyVersion(published.PolicyVersion, published.PolicySnapshotId, published.PolicySnapshotVisibility),
            RedactionVersion = SafeOptionalToken(published.RedactionVersion) ?? "chatbot.redaction.v1",
            RetentionVersion = SafeOptionalToken(published.RetentionVersion) ?? SafeOptionalToken(published.RetentionClass) ?? "collaboration_input",
            CompletionState = resolvedCompletionState,
            InvocationOrigin = resolvedInvocationOrigin,
            OutcomeCategory = resolvedCategory,
            AuthorityStatus = SafeOptionalToken(published.AuthorityStatus),
            ModelDetailVisibility = SafeOptionalToken(published.ModelDetailVisibility),
            SummaryLanguage = SafeLanguageTag(published.SummaryLanguage),
            SurfaceOrigin = SafeOptionalToken(published.SurfaceOrigin),
            RemediationAction = SafeOptionalToken(published.RemediationAction),
        };
    }

    internal static AiInvocationOrigin ResolveInvocationOrigin(
        AiInvocationOrigin? declared,
        string? providerIdentifier,
        string? failureCode,
        A5ProviderGateAssessment a5Assessment)
    {
        if (declared == AiInvocationOrigin.ConformanceFixture ||
            string.Equals(providerIdentifier, "deterministic-test", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(providerIdentifier, "conformance-fixture", StringComparison.OrdinalIgnoreCase))
        {
            return AiInvocationOrigin.ConformanceFixture;
        }

        if (declared == AiInvocationOrigin.A5Blocked ||
            string.Equals(providerIdentifier, "disabled", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(failureCode, "ai_provider_disabled", StringComparison.OrdinalIgnoreCase))
        {
            return AiInvocationOrigin.A5Blocked;
        }

        if (declared == AiInvocationOrigin.LiveProduction)
        {
            // AC1 / ARCH-39: A5-blocked records can NEVER be represented as live production invocations.
            return a5Assessment.IsLiveInvocationPermitted
                ? AiInvocationOrigin.LiveProduction
                : AiInvocationOrigin.A5Blocked;
        }

        return a5Assessment.IsLiveInvocationPermitted
            ? AiInvocationOrigin.LiveProduction
            : AiInvocationOrigin.A5Blocked;
    }

    private static AiSummaryCompletionState ResolveCompletionState(
        PublishedAiOutcomeEvent published,
        AiInvocationOrigin invocationOrigin)
    {
        if (published.CompletionState is { } explicitState && Enum.IsDefined(explicitState))
        {
            return explicitState;
        }

        if (!string.IsNullOrWhiteSpace(published.SupersededByAiOutcomeId))
        {
            return AiSummaryCompletionState.Superseded;
        }

        if (string.Equals(published.GeneratedSummaryRedactionState, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(published.GeneratedContentVisibility, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(published.RedactionState, "redacted", StringComparison.OrdinalIgnoreCase))
        {
            return AiSummaryCompletionState.Redacted;
        }

        if (published.OutcomeKind == AiOutcomeKind.CorrectedContextInvalidated ||
            published.OutcomeStatus == AiOutcomeStatus.Invalidated)
        {
            return AiSummaryCompletionState.Stale;
        }

        if (string.Equals(published.AiResponseProgressState, "rendering", StringComparison.OrdinalIgnoreCase) ||
            published.AiResponseIsTerminal == false ||
            published.OutcomeStatus == AiOutcomeStatus.Executing)
        {
            return AiSummaryCompletionState.Partial;
        }

        if (published.OutcomeStatus is AiOutcomeStatus.Failed or AiOutcomeStatus.Denied or AiOutcomeStatus.Blocked)
        {
            return invocationOrigin == AiInvocationOrigin.A5Blocked &&
                string.Equals(published.FailureCode, "ai_provider_disabled", StringComparison.OrdinalIgnoreCase)
                    ? AiSummaryCompletionState.Unavailable
                    : AiSummaryCompletionState.Failed;
        }

        if (published.OutcomeStatus == AiOutcomeStatus.Succeeded)
        {
            return AiSummaryCompletionState.Complete;
        }

        return AiSummaryCompletionState.Unavailable;
    }

    private static AiOutcomeCategory ResolveOutcomeCategory(PublishedAiOutcomeEvent published)
    {
        if (published.OutcomeCategory is { } explicitCategory && Enum.IsDefined(explicitCategory))
        {
            return explicitCategory;
        }

        if (published.OutcomeKind is AiOutcomeKind.Denial or AiOutcomeKind.Refusal ||
            published.OutcomeStatus is AiOutcomeStatus.Denied or AiOutcomeStatus.Blocked)
        {
            return AiOutcomeCategory.DeniedRequest;
        }

        if (published.OutcomeKind == AiOutcomeKind.ExecutionFailed ||
            published.OutcomeStatus == AiOutcomeStatus.Failed)
        {
            return AiOutcomeCategory.FailedRequest;
        }

        if (published.OutcomeKind is AiOutcomeKind.Proposal or AiOutcomeKind.ApprovalLinked ||
            published.OutcomeStatus is AiOutcomeStatus.Proposed or AiOutcomeStatus.PendingApproval)
        {
            return AiOutcomeCategory.Proposal;
        }

        if (published.OutcomeKind is AiOutcomeKind.ExecutionSucceeded or AiOutcomeKind.OutcomeRecorded &&
            published.OutcomeStatus == AiOutcomeStatus.Succeeded)
        {
            return published.RiskClass == AiActionRiskClass.LowRisk ||
                string.Equals(published.ExecutionOutcomeCode, "low-risk-assistance-generated", StringComparison.OrdinalIgnoreCase)
                    ? AiOutcomeCategory.AllowedResponse
                    : AiOutcomeCategory.CompletedExecution;
        }

        return AiOutcomeCategory.Proposal;
    }

    private static bool HasStableOutcomeIdentity(PublishedAiOutcomeEvent published)
        => IsSafeMetadataToken(published.ProposalId) ||
            IsSafeMetadataToken(published.OperationId) ||
            IsSafeMetadataToken(published.RequestId);

    private static IReadOnlyList<string>? SafeOptionalTokens(IReadOnlyList<string>? values)
        => values?.Where(IsSafeMetadataToken).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    private static string? SafeOptionalToken(string? value)
        => IsSafeMetadataToken(value) ? value : null;

    internal static string? SafeLanguageTag(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= 16 &&
            Bcp47LanguageTagRegex().IsMatch(value)
            ? value
            : null;

    private static string? ResolveAuthorizedPolicyVersion(
        string? policyVersion,
        string? policySnapshotId,
        string? policySnapshotVisibility)
    {
        if (string.Equals(policySnapshotVisibility, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(policySnapshotVisibility, "unavailable", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string? safePolicyVersion = SafeOptionalToken(policyVersion);
        if (safePolicyVersion is not null)
        {
            return safePolicyVersion;
        }

        return string.Equals(policySnapshotVisibility, "authorized", StringComparison.OrdinalIgnoreCase)
            ? SafeOptionalToken(policySnapshotId)
            : null;
    }

    [GeneratedRegex("^[a-zA-Z]{2,3}(-[a-zA-Z0-9]{2,8})*$", RegexOptions.CultureInvariant)]
    private static partial Regex Bcp47LanguageTagRegex();

    private static bool IsSafeActorType(string? value)
        => value is "ai" or "service" or "system";

    private static bool IsSafeMetadataToken(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= 256 &&
            value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');
}
