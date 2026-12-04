using System.Collections.Immutable;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Acceptance;
using Hexalith.ChatBot.Server.Governance.AiMediation;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Governance.AiMediation;

public sealed class AiActionPolicyEvaluatorTests
{
    [Fact]
    public async Task AllowedPolicyShouldPermitLowRiskReadOnlyAssistance()
    {
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(new(
            "tenant-alpha",
            1,
            "policy-snap-001",
            LowRiskAllowed: true,
            "read-only",
            ["summarize-visible-context"],
            IsFresh: true,
            IsValid: true)));

        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request(), TestContext.Current.CancellationToken);

        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.LowRiskExecuteAllowed);
        decision.ReasonCode.ShouldBe("low-risk-execute-allowed");
        decision.SafeNextAction.ShouldBe("none");
        decision.TenantId.ShouldBe("tenant-alpha");
        decision.PolicySnapshotId.ShouldBe("policy-snap-001");
        decision.PolicyVersion.ShouldBe(1);
    }

    /// <summary>Provider-owned collections cannot change the evidence attached to an existing policy reference.</summary>
    /// <param name="assignOnCopy">Whether collections are supplied through a record copy.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SnapshotShouldOwnItsPolicyCollections(bool assignOnCopy)
    {
        List<string> kinds = ["summarize-visible-context"];
        Dictionary<AiActionRiskActionClass, bool> restrictions = new()
        {
            [AiActionRiskActionClass.ModifiesState] = false,
        };
        TenantAiPolicySnapshot snapshot = assignOnCopy
            ? new TenantAiPolicySnapshot("tenant-alpha", 1, "policy-snap-001", true, "read-only", [], true, true)
                with { AssistanceKinds = kinds, LowRiskAllowedByActionClass = restrictions }
            : new("tenant-alpha", 1, "policy-snap-001", true, "read-only", kinds, true, true, restrictions);
        kinds[0] = "other-kind";
        restrictions[AiActionRiskActionClass.ModifiesState] = true;

        snapshot.AssistanceKinds.ShouldBe(["summarize-visible-context"]);
        IReadOnlyDictionary<AiActionRiskActionClass, bool> capturedRestrictions = snapshot.LowRiskAllowedByActionClass.ShouldNotBeNull();
        capturedRestrictions[AiActionRiskActionClass.ModifiesState].ShouldBeFalse();
        IList<string> capturedKinds = snapshot.AssistanceKinds.ShouldBeAssignableTo<IList<string>>();
        Should.Throw<NotSupportedException>(() => capturedKinds[0] = "other-kind");
        IDictionary<AiActionRiskActionClass, bool> dictionary =
            capturedRestrictions.ShouldBeAssignableTo<IDictionary<AiActionRiskActionClass, bool>>();
        Should.Throw<NotSupportedException>(() => dictionary[AiActionRiskActionClass.ModifiesState] = true);
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(snapshot));
        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request(), TestContext.Current.CancellationToken);
        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.LowRiskExecuteAllowed);
        decision.PolicySnapshotId.ShouldBe("policy-snap-001");
    }

    /// <summary>A collection that throws while the provider constructs evidence follows the unavailable path.</summary>
    /// <param name="throwFromRestrictions">Whether the throwing collection is the restriction map.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThrowingProviderCollectionMustReturnRedactedUnavailable(bool throwFromRestrictions)
    {
        // The default immutable array is uninitialized and throws when enumerated.
        ImmutableArray<string> uninitializedKinds = default;
        IReadOnlyList<string> kinds = throwFromRestrictions ? ["summarize-visible-context"] : uninitializedKinds;
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(null, buildSnapshot: () =>
            new("tenant-alpha", 1, "policy-snap-001", true, "read-only", kinds, true, true,
                throwFromRestrictions ? new ThrowingAiPolicyRestrictionMap() : null)));

        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request(), TestContext.Current.CancellationToken);

        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.Blocked);
        decision.AllowsLowRiskExecution.ShouldBeFalse();
        decision.SafeNextAction.ShouldBe("none");
        decision.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        decision.PolicySnapshotId.ShouldBe("unavailable");
        decision.TenantId.ShouldBeNull();
        decision.PolicyVersion.ShouldBeNull();
        System.Text.Json.JsonSerializer.Serialize(decision).ShouldNotContain("restricted-policy-map-detail");
    }

    /// <summary>Pins the Story 13.2 acceptance provider to the exact tuple the evaluator requires.</summary>
    [Fact]
    public async Task Story132AcceptanceProviderMustResolveTheExactRequestedTuple()
    {
        DefaultAiActionPolicyEvaluator evaluator = new(new Story132AcceptanceTenantAiPolicySnapshotProvider());

        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request(), TestContext.Current.CancellationToken);

        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.LowRiskExecuteAllowed);
        decision.TenantId.ShouldBe("tenant-alpha");
        decision.PolicySnapshotId.ShouldBe("policy-snap-001");
        decision.PolicyVersion.ShouldBe(1);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task SyntheticStaleOrInvalidPolicyMustBlockAndRedactResolvedReferences(bool fresh, bool valid)
    {
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(new(
            "tenant-alpha",
            1,
            "policy-snap-001",
            LowRiskAllowed: true,
            "read-only",
            ["summarize-visible-context"],
            fresh,
            valid)));

        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request(), TestContext.Current.CancellationToken);

        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.Blocked);
        decision.AllowsLowRiskExecution.ShouldBeFalse();
        decision.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        decision.SafeNextAction.ShouldBe("none");
        decision.PolicySnapshotId.ShouldBe("unavailable");
        decision.TenantId.ShouldBeNull();
        decision.PolicyVersion.ShouldBeNull();
    }

    [Fact]
    public async Task DisallowedLowRiskPolicyShouldRouteToApproval()
    {
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(new(
            "tenant-alpha",
            1,
            "policy-snap-001",
            LowRiskAllowed: false,
            "read-only",
            ["summarize-visible-context"],
            IsFresh: true,
            IsValid: true)));

        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request(), TestContext.Current.CancellationToken);

        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.LowRiskRoutedToApproval);
        decision.ReasonCode.ShouldBe("low_risk_policy_false");
        decision.SafeNextAction.ShouldBe("review-ai-action");
        decision.TenantId.ShouldBe("tenant-alpha");
        decision.PolicySnapshotId.ShouldBe("policy-snap-001");
        decision.PolicyVersion.ShouldBe(1);
    }

    [Theory]
    [InlineData("package-id", "missing_context_package")]
    [InlineData("whitespace-package-id", "missing_context_package")]
    [InlineData("whitespace-package-version", "missing_context_package")]
    [InlineData("package-version", "missing_context_package")]
    [InlineData("effect-surface", "risk_not_low_risk")]
    [InlineData("risk", "risk_not_low_risk")]
    [InlineData("risk-action-classes", "risk_not_low_risk")]
    [InlineData("project-authorization", "missing_project_authorization")]
    public async Task PrePolicyChecksShouldRouteToApprovalWithoutReadingPolicy(string missing, string reason)
    {
        int reads = 0;
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(null, onRead: () => reads++));
        AiActionPolicyEvaluationRequest request = missing switch
        {
            "package-id" => Request() with { ContextPackageId = string.Empty },
            "package-version" => Request() with { ContextPackageVersion = string.Empty },
            "whitespace-package-id" => Request() with { ContextPackageId = "  " },
            "whitespace-package-version" => Request() with { ContextPackageVersion = "  " },
            "effect-surface" => Request() with { EffectSurface = "project-conversation" },
            "risk" => Request(riskClass: AiActionRiskClass.ApprovalRequired),
            "risk-action-classes" => Request(actionClasses: ["modifies-state"]),
            "project-authorization" => Request(hasProjectAuthorization: false),
            _ => throw new ArgumentOutOfRangeException(nameof(missing)),
        };

        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(request, TestContext.Current.CancellationToken);

        reads.ShouldBe(0);
        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.LowRiskRoutedToApproval);
        decision.ReasonCode.ShouldBe(reason);
        decision.SafeNextAction.ShouldBe("review-ai-action");
        decision.PolicySnapshotId.ShouldBe("unavailable");
        decision.TenantId.ShouldBeNull();
        decision.PolicyVersion.ShouldBeNull();
    }

    [Fact]
    public async Task PreCanceledCallerMustNotReadPolicy()
    {
        int reads = 0;
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(null, onRead: () => reads++));
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        caller.Cancel();

        OperationCanceledException canceled = await Should.ThrowAsync<OperationCanceledException>(
            () => evaluator.EvaluateAsync(Request(), caller.Token).AsTask());

        canceled.CancellationToken.ShouldBe(caller.Token);
        reads.ShouldBe(0);
    }

    [Fact]
    public async Task PerActionClassPolicyCannotDowngradeMandatoryEffectsEvenWhenEnabled()
    {
        int reads = 0;
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(new(
            "tenant-alpha",
            1,
            "policy-snap-001",
            LowRiskAllowed: false,
            "read-only",
            ["summarize-visible-context"],
            IsFresh: true,
            IsValid: true,
            LowRiskAllowedByActionClass: new Dictionary<AiActionRiskActionClass, bool>
            {
                [AiActionRiskActionClass.ModifiesState] = true,
                [AiActionRiskActionClass.ExposesFiles] = false,
                [AiActionRiskActionClass.SendsExternal] = false,
                [AiActionRiskActionClass.CreatesTasks] = false,
                [AiActionRiskActionClass.InvokesTools] = false,
                [AiActionRiskActionClass.ActsOnBehalf] = false,
            }), onRead: () => reads++));

        AiActionPolicyDecision enabledEffect = await evaluator.EvaluateAsync(
            Request(actionClasses: ["modifies-state"]),
            TestContext.Current.CancellationToken);
        AiActionPolicyDecision mixedEffects = await evaluator.EvaluateAsync(
            Request(actionClasses: ["modifies-state", "exposes-files"]),
            TestContext.Current.CancellationToken);

        reads.ShouldBe(0);
        enabledEffect.Kind.ShouldBe(AiActionPolicyDecisionKind.LowRiskRoutedToApproval);
        enabledEffect.ReasonCode.ShouldBe("risk_not_low_risk");
        enabledEffect.SafeNextAction.ShouldBe("review-ai-action");
        enabledEffect.TenantId.ShouldBeNull();
        enabledEffect.PolicyVersion.ShouldBeNull();
        enabledEffect.PolicySnapshotId.ShouldBe("unavailable");
        mixedEffects.Kind.ShouldBe(AiActionPolicyDecisionKind.LowRiskRoutedToApproval);
        mixedEffects.ReasonCode.ShouldBe("risk_not_low_risk");
        mixedEffects.SafeNextAction.ShouldBe("review-ai-action");
        mixedEffects.TenantId.ShouldBeNull();
        mixedEffects.PolicyVersion.ShouldBeNull();
        mixedEffects.PolicySnapshotId.ShouldBe("unavailable");
    }

    [Fact]
    public async Task UnavailablePolicyShouldBlockLowRiskExecution()
    {
        DefaultAiActionPolicyEvaluator unavailable = new(new FixedProvider(null));

        AiActionPolicyDecision missingSnapshot = await unavailable.EvaluateAsync(
            Request(),
            TestContext.Current.CancellationToken);

        missingSnapshot.Kind.ShouldBe(AiActionPolicyDecisionKind.Blocked);
        missingSnapshot.AllowsLowRiskExecution.ShouldBeFalse();
        missingSnapshot.SafeNextAction.ShouldBe("none");
        missingSnapshot.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        missingSnapshot.PolicySnapshotId.ShouldBe("unavailable");
        missingSnapshot.TenantId.ShouldBeNull();
        missingSnapshot.PolicyVersion.ShouldBeNull();
    }

    [Fact]
    public async Task UnknownActionClassPolicyShouldRouteToApproval()
    {
        DefaultAiActionPolicyEvaluator unknownClass = new(new FixedProvider(new(
            "tenant-alpha",
            1,
            "policy-snap-001",
            LowRiskAllowed: true,
            "read-only",
            ["summarize-visible-context"],
            IsFresh: true,
            IsValid: true,
            LowRiskAllowedByActionClass: TenantPolicyAllowedByClass())));

        AiActionPolicyDecision decision = await unknownClass.EvaluateAsync(
            Request(actionClasses: ["custom-class"]),
            TestContext.Current.CancellationToken);

        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.LowRiskRoutedToApproval);
        decision.ReasonCode.ShouldBe("risk_not_low_risk");
        decision.SafeNextAction.ShouldBe("review-ai-action");
        decision.TenantId.ShouldBeNull();
        decision.PolicyVersion.ShouldBeNull();
        decision.PolicySnapshotId.ShouldBe("unavailable");
    }

    [Theory]
    [InlineData("read-only", "other-kind")]
    [InlineData("project-conversation", "summarize-visible-context")]
    [InlineData("read-only", null)]
    public async Task SurfaceMismatchMustKeepTheExactResolvedReference(string surface, string? kind)
    {
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(new(
            "tenant-alpha", 1, "policy-snap-001", true, surface, kind is null ? [] : [kind], true, true)));

        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request(), TestContext.Current.CancellationToken);

        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.LowRiskRoutedToApproval);
        decision.ReasonCode.ShouldBe("policy_surface_mismatch");
        decision.SafeNextAction.ShouldBe("review-ai-action");
        decision.TenantId.ShouldBe("tenant-alpha");
        decision.PolicyVersion.ShouldBe(1);
        decision.PolicySnapshotId.ShouldBe("policy-snap-001");
    }

    [Theory]
    [InlineData("read-only", "bad/kind")]
    [InlineData("bad/surface", "summarize-visible-context")]
    [InlineData("read-only", "summarize-visible-context", "bad/kind")]
    [InlineData("read-only", "bad/kind", "summarize-visible-context")]
    [InlineData("read-only", "summarize-visible-context", "bad/kind", "classify-within-visible-context")]
    [InlineData("read-only", "summarize-visible-context", "")]
    [InlineData("read-only", "summarize-visible-context", " ")]
    [InlineData("read-only", "summarize-visible-context", null)]
    public async Task SyntheticUnsafeSnapshotTokensMustNotPermitExecution(string surface, params string?[] kinds)
    {
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(new(
            "tenant-alpha", 1, "policy-snap-001", true, surface, [.. kinds.Select(static kind => kind!)], true, true)));

        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request(), TestContext.Current.CancellationToken);

        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.Blocked);
        decision.AllowsLowRiskExecution.ShouldBeFalse();
        decision.SafeNextAction.ShouldBe("none");
        decision.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        decision.PolicySnapshotId.ShouldBe("unavailable");
        decision.TenantId.ShouldBeNull();
        decision.PolicyVersion.ShouldBeNull();
        string safe = System.Text.Json.JsonSerializer.Serialize(decision);
        safe.ShouldNotContain("bad/kind");
        safe.ShouldNotContain("bad/surface");
    }

    [Fact]
    public async Task SyntheticMalformedRequestTenantMustNotBeAcceptedWhenProviderEchoesIt()
    {
        int reads = 0;
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(new("bad/tenant", 1, "policy-snap-001", true, "read-only", ["summarize-visible-context"], true, true), onRead: () => reads++));

        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request() with { TenantId = "bad/tenant" }, TestContext.Current.CancellationToken);

        reads.ShouldBe(0);
        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.Blocked);
        decision.AllowsLowRiskExecution.ShouldBeFalse();
        decision.SafeNextAction.ShouldBe("none");
        decision.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        decision.PolicySnapshotId.ShouldBe("unavailable");
        decision.TenantId.ShouldBeNull();
        decision.PolicyVersion.ShouldBeNull();
        System.Text.Json.JsonSerializer.Serialize(decision).ShouldNotContain("bad/tenant");
    }

    [Theory]
    [InlineData("malformed/id")]
    [InlineData("")]
    [InlineData("unavailable")]
    public async Task SyntheticInvalidRequestSnapshotIdMustNotBeAcceptedWhenProviderEchoesIt(string id)
    {
        int reads = 0;
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(new("tenant-alpha", 1, id, true, "read-only", ["summarize-visible-context"], true, true), onRead: () => reads++));

        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request() with { RequestedPolicySnapshotId = id }, TestContext.Current.CancellationToken);

        reads.ShouldBe(0);
        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.Blocked);
        decision.AllowsLowRiskExecution.ShouldBeFalse();
        decision.SafeNextAction.ShouldBe("none");
        decision.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        decision.PolicySnapshotId.ShouldBe("unavailable");
        decision.TenantId.ShouldBeNull();
        decision.PolicyVersion.ShouldBeNull();
        System.Text.Json.JsonSerializer.Serialize(decision).ShouldNotContain("malformed/id");
    }

    [Theory]
    [InlineData("foreign-tenant", "restricted-policy", 7)]
    [InlineData("tenant-alpha", "restricted-policy", 7)]
    [InlineData("tenant-alpha", "policy-snap-001", 0)]
    public async Task SyntheticUnresolvedReferencesMustNotPermitExecutionOrRevealProviderMetadata(string tenant, string id, long version)
    {
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(new(tenant, version, id, true, "read-only", ["summarize-visible-context"], true, true)));
        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request(), TestContext.Current.CancellationToken);
        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.Blocked);
        decision.AllowsLowRiskExecution.ShouldBeFalse();
        decision.SafeNextAction.ShouldBe("none");
        decision.PolicySnapshotId.ShouldBe("unavailable");
        decision.TenantId.ShouldBeNull();
        decision.PolicyVersion.ShouldBeNull();
        decision.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        System.Text.Json.JsonSerializer.Serialize(decision).ShouldNotContain("restricted-policy");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("malformed/id")]
    public async Task SyntheticMissingOrMalformedReferencesMustNeverSelectADefault(string? id)
    {
        int reads = 0;
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(new("tenant-alpha", 1, "policy-snap-001", true, "read-only", ["summarize-visible-context"], true, true), onRead: () => reads++));
        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request() with { RequestedPolicySnapshotId = id }, TestContext.Current.CancellationToken);
        decision.AllowsLowRiskExecution.ShouldBeFalse();
        reads.ShouldBe(0);
        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.Blocked);
        decision.SafeNextAction.ShouldBe("none");
        decision.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        decision.PolicySnapshotId.ShouldBe("unavailable");
        decision.TenantId.ShouldBeNull();
        decision.PolicyVersion.ShouldBeNull();
    }

    [Fact]
    public async Task SyntheticUnavailableOrMalformedProviderMustNotLeakItsFailureOrGrantPermission()
    {
        foreach (DefaultAiActionPolicyEvaluator evaluator in new DefaultAiActionPolicyEvaluator[]
        {
            new(new FixedProvider(null, fails: true)),
            new(new FixedProvider(new("tenant-alpha", 1, "policy-snap-001", true, "read-only", null!, true, true))),
        })
        {
            AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request(), TestContext.Current.CancellationToken);
            decision.Kind.ShouldBe(AiActionPolicyDecisionKind.Blocked);
            decision.AllowsLowRiskExecution.ShouldBeFalse();
            decision.SafeNextAction.ShouldBe("none");
            decision.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
            decision.PolicySnapshotId.ShouldBe("unavailable");
            decision.TenantId.ShouldBeNull();
            decision.PolicyVersion.ShouldBeNull();
            System.Text.Json.JsonSerializer.Serialize(decision).ShouldNotContain("restricted-provider-detail");
        }
    }

    [Fact]
    public async Task IndependentProviderCancellationMustReturnRedactedUnavailableWhileCallerRemainsActive()
    {
        using CancellationTokenSource provider = new();
        provider.Cancel();
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(null,
            failure: new OperationCanceledException("restricted-provider-timeout", provider.Token)));

        AiActionPolicyDecision decision = await evaluator.EvaluateAsync(Request(), TestContext.Current.CancellationToken);

        TestContext.Current.CancellationToken.IsCancellationRequested.ShouldBeFalse();
        decision.Kind.ShouldBe(AiActionPolicyDecisionKind.Blocked);
        decision.AllowsLowRiskExecution.ShouldBeFalse();
        decision.SafeNextAction.ShouldBe("none");
        decision.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        decision.PolicySnapshotId.ShouldBe("unavailable");
        decision.TenantId.ShouldBeNull();
        decision.PolicyVersion.ShouldBeNull();
        System.Text.Json.JsonSerializer.Serialize(decision).ShouldNotContain("restricted-provider-timeout");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualCallerCancellationDuringProviderResolutionMustPropagate(bool providerThrows)
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(null,
            failure: providerThrows ? new OperationCanceledException(caller.Token) : null, onRead: caller.Cancel));

        OperationCanceledException canceled = await Should.ThrowAsync<OperationCanceledException>(() => evaluator.EvaluateAsync(Request(), caller.Token).AsTask());

        canceled.CancellationToken.ShouldBe(caller.Token);
    }

    [Fact]
    public async Task CallerCancellationMustWinOverANonCancellationProviderFailure()
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        DefaultAiActionPolicyEvaluator evaluator = new(new FixedProvider(null, fails: true, onRead: caller.Cancel));

        await Should.ThrowAsync<OperationCanceledException>(() => evaluator.EvaluateAsync(Request(), caller.Token).AsTask());
    }

    [Fact]
    public async Task ProductionPolicyProviderMustRemainUnavailable()
    {
        (await new UnavailableTenantAiPolicySnapshotProvider().TryGetAsync("tenant-alpha", "project-001", "policy-snap-001", TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    private static AiActionPolicyEvaluationRequest Request(
        string contextPackageId = "context-package-001",
        AiActionRiskClass riskClass = AiActionRiskClass.LowRisk,
        bool hasProjectAuthorization = true,
        IReadOnlyList<string>? actionClasses = null)
        => new(
            "tenant-alpha",
            "project-001",
            "proposal-001",
            contextPackageId,
            "v1",
            "policy-snap-001",
            riskClass,
            actionClasses ?? [],
            "read-only",
            "summarize-visible-context",
            hasProjectAuthorization);

    private static IReadOnlyDictionary<AiActionRiskActionClass, bool> TenantPolicyAllowedByClass()
        => new Dictionary<AiActionRiskActionClass, bool>
        {
            [AiActionRiskActionClass.ModifiesState] = true,
            [AiActionRiskActionClass.ExposesFiles] = true,
            [AiActionRiskActionClass.SendsExternal] = true,
            [AiActionRiskActionClass.CreatesTasks] = true,
            [AiActionRiskActionClass.InvokesTools] = true,
            [AiActionRiskActionClass.ActsOnBehalf] = true,
        };

    private sealed class FixedProvider(
        TenantAiPolicySnapshot? snapshot,
        bool fails = false,
        Exception? failure = null,
        Action? onRead = null,
        Func<TenantAiPolicySnapshot>? buildSnapshot = null) : ITenantAiPolicySnapshotProvider
    {
        public ValueTask<TenantAiPolicySnapshot?> TryGetAsync(
            string tenantId,
            string projectId,
            string? requestedPolicySnapshotId,
            CancellationToken cancellationToken)
        {
            onRead?.Invoke();
            if (failure is not null) { throw failure; }
            return fails ? throw new IOException("restricted-provider-detail") : ValueTask.FromResult(buildSnapshot?.Invoke() ?? snapshot);
        }
    }
}
