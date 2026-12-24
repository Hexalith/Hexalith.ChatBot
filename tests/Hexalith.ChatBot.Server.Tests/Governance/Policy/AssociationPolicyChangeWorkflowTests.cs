using System.Security.Claims;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Operations;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Governance.Policy;

public sealed class AssociationPolicyChangeWorkflowTests
{
    private const string Tenant = "synthetic-tenant";
    private const string Project = "synthetic-project";
    private static readonly ChatBotRequestContext Initiator = Actor("initiator");
    private static readonly ChatBotRequestContext Approver = Actor("approver");

    [Fact]
    public async Task ActivatesAndRollsBackProspectivelyWithoutRewritingDecisionVersions()
    {
        Fixture fixture = new();
        SubmitTenantPolicyChange first = fixture.Proposal("first",
            [new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.94)]);
        (await fixture.ActivateAsync(first)).ShouldBeNull();
        ImmutableTenantPolicySnapshot firstVersion = fixture.Workflow.History.Snapshots.Single();

        var signal = new AssociationDeterministicSignal(AssociationSignalClass.ConversationThreadIdentifier, Project, "capture-a", "digest-a", 0.95, false);
        var thresholds = AssociationPolicyValues.Read(firstVersion.Values, firstVersion.SnapshotId, null).Thresholds;
        AssociationScoringComputation score = DeterministicAssociationScorer.Score(new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV", "01ARZ3NDEKTSV4RRFFQ69G5FAY", "mailbox-a", "conversation-a",
            "thread-a", [signal], [new(Project, null, [signal])], [], thresholds, fixture.UtcNow,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW", RequiredEvidence: []));
        score.Result.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        var historicalDecision = new GovernedOperationState();
        var command = new ScoreMailboxMessageAssociation("01ARZ3NDEKTSV4RRFFQ69G5FAV",
            score.Result.IntakeId, score.Result.SourceMailboxId, score.Result.SourceConversationId, score.Result.SourceThreadId,
            score.Signals, thresholds, score.Candidates, score.Exclusions, score.Result, score.Result.KernelVersion);
        AssociationRoutingAudit audit = new(command.AssociationId, command.AssociationId, Tenant, "synthetic-worker",
            "service", "worker", score.Result.CorrelationId, 0, 1, new string('a', 64),
            AssociationRoutingAudit.PolicyFingerprint(AssociationPolicyValues.Read(firstVersion.Values, firstVersion.SnapshotId, null)),
            [], AssociationRoutingAudit.Digest(command), AssociationRoutingAudit.ReasonFor(score.Result), false);
        var envelope = new Hexalith.EventStore.Contracts.Commands.CommandEnvelope(
            command.AssociationId, Tenant, "chatbot", command.AssociationId, nameof(ScoreMailboxMessageAssociation),
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(audit.Bind(command)), score.Result.CorrelationId, null,
            "synthetic-worker", new() { ["actorType"] = "service", ["surfaceOrigin"] = "worker" });
        object committed = GovernedOperationAggregate.Handle(command, null, envelope).Events.ShouldHaveSingleItem();
        historicalDecision.Apply(committed.ShouldBeOfType<MailboxEmailAssociatedToProject>());

        fixture.Advance();
        (await fixture.ActivateAsync(fixture.Proposal("second",
            [new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.98)]))).ShouldBeNull();
        fixture.Advance();
        SubmitTenantPolicyChange rollback = fixture.Proposal("rollback",
            [new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.94)], "eval-rollback", firstVersion.SnapshotId);
        fixture.Run = fixture.PassingRun(rollback);
        (await fixture.ActivateAsync(rollback)).ShouldBeNull();

        fixture.Workflow.History.Snapshots.Count.ShouldBe(3);
        ImmutableTenantPolicySnapshot current = fixture.Workflow.History.Snapshots[^1];
        current.PolicyVersion.ShouldBe(3);
        current.SnapshotId.ShouldBe(rollback.ProposedPolicySnapshotId);
        current.SupersedesSnapshotId.ShouldBe("snapshot-second");
        current.RollbackSnapshotId.ShouldBe(firstVersion.SnapshotId);
        current.Values.Values.Single(value => value.KnobId == TenantPolicyKnobIds.AssociationTHigh).NumberValue.ShouldBe(0.94);
        current.AssociationAudit!.Intent.InitiatorId.ShouldBe(Initiator.SubjectId);
        current.AssociationAudit.Intent.ApproverId.ShouldBe(Approver.SubjectId);
        current.AssociationAudit.Intent.Justification.ShouldBe("Reviewed the exact frozen policy.");
        current.AssociationAudit.EvaluationRunReference.ShouldBe("eval-rollback");
        fixture.Workflow.History.Snapshots[0].ShouldBeSameAs(firstVersion);
        historicalDecision.AssociationDecisionSource!.ThresholdPolicyVersion.ShouldBe(firstVersion.SnapshotId);
        historicalDecision.AssociationDecisionSource.DerivationKernelVersion.ShouldBe(DeterministicAssociationScorer.CurrentKernelVersion);
    }

    [Fact]
    public async Task RollbackCanRestoreRevisionZeroAndLinksBothPolicyAndAuditPredecessors()
    {
        Fixture fixture = new();
        string defaultId = AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion;
        (await fixture.ActivateAsync(fixture.Proposal("first",
            [new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.94)]))).ShouldBeNull();
        ImmutableTenantPolicySnapshot predecessor = fixture.Workflow.History.Snapshots.Single();
        fixture.Advance();

        SubmitTenantPolicyChange rollback = fixture.Proposal("rollback-default",
            [new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.90)], "eval-default", defaultId);
        fixture.Run = fixture.PassingRun(rollback);
        (await fixture.ActivateAsync(rollback)).ShouldBeNull();

        ImmutableTenantPolicySnapshot restored = fixture.Workflow.History.Snapshots[^1];
        restored.RollbackSnapshotId.ShouldBe(defaultId);
        restored.SupersedesSnapshotId.ShouldBe(predecessor.SnapshotId);
        AssociationPolicyActivationAudit audit = restored.AssociationAudit.ShouldNotBeNull();
        audit.Envelope.PredecessorHash.ShouldBe(predecessor.AssociationAudit!.RecordHash);
        audit.Envelope.ReplayRunId.ShouldBe("synthetic-association-policy");
        audit.Intent.InitiatorTenantGrant.ShouldStartWith("Tenants:");
        audit.Intent.ApproverTenantGrant.ShouldStartWith("Tenants:");
        AssociationPolicyValues.Fingerprint(restored.Values).ShouldBe(AssociationPolicyValues.Fingerprint(new(TenantPolicySchema.DefaultM0Values)));
    }

    [Theory]
    [InlineData("missing-run")]
    [InlineData("wrong-run")]
    [InlineData("stale-run")]
    [InlineData("audit-unavailable")]
    [InlineData("audit-drift")]
    [InlineData("initiator-revoked")]
    [InlineData("initiator-grant-changed")]
    [InlineData("tenant-grant-revoked")]
    [InlineData("audit-outcome-drift")]
    [InlineData("audit-predecessor-drift")]
    [InlineData("self-approval")]
    [InlineData("machine-approval")]
    [InlineData("wrong-tenant")]
    [InlineData("expired")]
    [InlineData("fingerprint-drift")]
    [InlineData("scope-drift")]
    public async Task FailedApprovalRetainsPolicyHistory(string failure)
    {
        Fixture fixture = new();
        SubmitTenantPolicyChange proposal = fixture.Proposal("first",
            [new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.85)], "eval-first");
        fixture.Run = fixture.PassingRun(proposal);
        (await fixture.Workflow.SubmitAsync(proposal, Initiator, TestContext.Current.CancellationToken)).ShouldBeNull();
        TenantPolicySnapshotHistory submitted = fixture.Workflow.History;
        ApproveTenantPolicyChange approval = fixture.Approval(proposal);
        ChatBotRequestContext actor = Approver;
        switch (failure)
        {
            case "missing-run": fixture.Run = null; break;
            case "wrong-run": fixture.Run = fixture.Run! with { PolicyFingerprint = "different-policy" }; break;
            case "stale-run": fixture.Run = fixture.Run! with { ExpiresAtUtc = fixture.UtcNow }; break;
            case "audit-unavailable": fixture.AuditUnavailable = true; break;
            case "audit-drift": fixture.AuditDrift = true; break;
            case "audit-outcome-drift": fixture.TransformAudit = value => value with { Outcome = "denied" }; break;
            case "audit-predecessor-drift": fixture.TransformAudit = value => value with { PredecessorHash = "different-predecessor" }; break;
            case "initiator-revoked": fixture.RevokeInitiator = true; break;
            case "tenant-grant-revoked": fixture.RevokeInitiatorTenant = true; break;
            case "initiator-grant-changed": fixture.Version = "new-grant-version"; break;
            case "self-approval": actor = Initiator; approval = approval with { ApproverRef = Initiator.SubjectId }; break;
            case "machine-approval": actor = Actor(Approver.SubjectId, "service"); break;
            case "wrong-tenant": actor = Actor(Approver.SubjectId, tenant: "another-tenant"); break;
            case "expired": fixture.UtcNow = approval.ExpiresAtUtc!.Value; break;
            case "fingerprint-drift": approval = approval with { PolicyFingerprint = "different-policy" }; break;
            case "scope-drift": approval = approval with { ChangedKnobIds = [TenantPolicyKnobIds.AssociationTLow] }; break;
        }

        (await fixture.Workflow.ApproveAsync(approval, actor, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        fixture.Workflow.History.ShouldBeSameAs(submitted);
        fixture.Workflow.History.Snapshots.ShouldBeEmpty();
    }

    [Fact]
    public async Task ConcurrentApprovalsAppendOnlyTheExpectedSuccessor()
    {
        Fixture fixture = new();
        SubmitTenantPolicyChange first = fixture.Proposal("first", [new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.94)]);
        SubmitTenantPolicyChange second = fixture.Proposal("second", [new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.96)]);
        (await fixture.Workflow.SubmitAsync(first, Initiator, TestContext.Current.CancellationToken)).ShouldBeNull();
        (await fixture.Workflow.SubmitAsync(second, Initiator, TestContext.Current.CancellationToken)).ShouldBeNull();

        fixture.AuditBarrier = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string?> approval1 = fixture.Workflow.ApproveAsync(fixture.Approval(first), Approver, TestContext.Current.CancellationToken).AsTask();
        Task<string?> approval2 = fixture.Workflow.ApproveAsync(fixture.Approval(second), Approver, TestContext.Current.CancellationToken).AsTask();
        fixture.AuditBarrier.SetResult();
        string?[] outcomes = await Task.WhenAll(approval1, approval2);
        outcomes.Count(static result => result is null).ShouldBe(1);
        outcomes.ShouldContain("tenant_policy_stale_source");
        fixture.Workflow.History.Snapshots.Count.ShouldBe(1);
    }

    [Fact]
    public async Task RuleChangesBindTheCapturedSelectorAndBothCurrentProjectGrants()
    {
        Fixture fixture = new();
        var rule = new MailboxRoutingRule("route-a", MailboxRoutingRuleKind.SourceContext, "source-a", Project, 1, "configured");
        SubmitTenantPolicyChange proposal = fixture.Proposal("rules",
            [new(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue: [rule])], "eval-rules");
        fixture.Run = fixture.PassingRun(proposal);
        fixture.CapturedSourceContext = "source-b";
        (await fixture.Workflow.SubmitAsync(proposal, Initiator, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        fixture.Workflow.History.Proposals.ShouldBeEmpty();

        fixture.CapturedSourceContext = "source-a";
        (await fixture.Workflow.SubmitAsync(proposal, Initiator, TestContext.Current.CancellationToken)).ShouldBeNull();
        TenantPolicySnapshotHistory submitted = fixture.Workflow.History;
        fixture.RefuseApproverProject = true;
        (await fixture.Workflow.ApproveAsync(fixture.Approval(proposal), Approver, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        fixture.Workflow.History.ShouldBeSameAs(submitted);
        fixture.RefuseApproverProject = false;

        (await fixture.Workflow.ApproveAsync(fixture.Approval(proposal), Approver, TestContext.Current.CancellationToken)).ShouldBeNull();
        fixture.Workflow.History.Snapshots.Single().AssociationAudit!.Intent.RuleScopeFingerprint.Length.ShouldBe(64);
    }

    [Fact]
    public async Task M0RejectsM1CorrectionEvidenceKnobAtSubmitAndM0ToM1PreviewActivatesWithM1CalibrationAndRollsBackToM0()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        Fixture fixture = new();

        // Pre-existing M0 fingerprint compatibility: DefaultM0Values must hash identically to the legacy 4-field shape.
        string legacyM0Fingerprint = Hexalith.EventStore.Client.Subscriptions.EventStorePayloadFingerprint.Compute(
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
            {
                THigh = AssociationThresholdPolicySnapshot.DefaultM0High,
                TLow = AssociationThresholdPolicySnapshot.DefaultM0Low,
                Rules = Array.Empty<MailboxRoutingRule>(),
                RequiredEvidence = Array.Empty<AssociationSignalClass>(),
            }));
        AssociationPolicyValues.Fingerprint(new(TenantPolicySchema.DefaultM0Values)).ShouldBe(legacyM0Fingerprint);

        // First activate a baseline M0 snapshot so we can verify rollback to both a historical M0 snapshot and DefaultM0.
        SubmitTenantPolicyChange m0Baseline = fixture.Proposal("m0-baseline",
            [new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.94)]);
        (await fixture.ActivateAsync(m0Baseline)).ShouldBeNull();
        ImmutableTenantPolicySnapshot baselineSnapshot = fixture.Workflow.History.Snapshots.Single();
        fixture.Advance();

        // Submitting the M1Preview knob under M0 schema must fail cleanly at SubmitAsync (never crashing ApproveAsync).
        SubmitTenantPolicyChange illegalUnderM0 = fixture.Proposal(
            "illegal-m0",
            [new(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: true)],
            evaluation: "eval-m1-illegal",
            schemaVersion: TenantPolicySchemaVersions.M0);
        (await fixture.Workflow.SubmitAsync(illegalUnderM0, Initiator, token)).ShouldBe("invalid_tenant_policy_change");

        // Upgrade M0 -> M1Preview activating AssociationCorrectionEvidenceEnabled = true.
        SubmitTenantPolicyChange m1Enable = fixture.Proposal(
            "m1-enable",
            [new(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: true)],
            evaluation: "eval-m1-enable",
            schemaVersion: TenantPolicySchemaVersions.M1Preview);
        (await fixture.Workflow.SubmitAsync(m1Enable, Initiator, token)).ShouldBeNull();

        // An M0 scorer calibration run must be rejected when enabling M1 correction evidence.
        fixture.Run = fixture.PassingRun(m1Enable, DeterministicAssociationScorer.CurrentKernelVersion);
        (await fixture.Workflow.ApproveAsync(fixture.Approval(m1Enable), Approver, token))
            .ShouldBe("association_calibration_unavailable");

        // An M1 scorer calibration run activates cleanly and binds ScorerVersion = CurrentM1KernelVersion.
        fixture.Run = fixture.PassingRun(m1Enable, CorrectionLearnedSignalScorer.CurrentM1KernelVersion);
        (await fixture.Workflow.ApproveAsync(fixture.Approval(m1Enable), Approver, token)).ShouldBeNull();
        ImmutableTenantPolicySnapshot m1Snapshot = fixture.Workflow.History.Snapshots[^1];
        m1Snapshot.SchemaVersion.ShouldBe(TenantPolicySchemaVersions.M1Preview);
        m1Snapshot.AssociationAudit.ShouldNotBeNull().Intent.ScorerVersion
            .ShouldBe(CorrectionLearnedSignalScorer.CurrentM1KernelVersion);
        AssociationPolicyResolver resolver = new(new SingleSnapshotPolicySource(m1Snapshot), fixture);
        EffectiveAssociationPolicy? resolvedM1 = await resolver.ResolveAsync(Tenant, token);
        resolvedM1.ShouldNotBeNull().CorrectionEvidenceEnabled.ShouldBeTrue();

        // Roll back from M1Preview back to the historical M0 baseline snapshot (no one-way schema trap).
        fixture.Advance();
        SubmitTenantPolicyChange rollbackToBaseline = fixture.Proposal(
            "rollback-m0-baseline",
            [new(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: false)],
            rollback: baselineSnapshot.SnapshotId,
            schemaVersion: TenantPolicySchemaVersions.M0);
        (await fixture.ActivateAsync(rollbackToBaseline)).ShouldBeNull();
        ImmutableTenantPolicySnapshot restoredBaseline = fixture.Workflow.History.Snapshots[^1];
        restoredBaseline.SchemaVersion.ShouldBe(TenantPolicySchemaVersions.M0);
        restoredBaseline.RollbackSnapshotId.ShouldBe(baselineSnapshot.SnapshotId);
        restoredBaseline.AssociationAudit!.Intent.ScorerVersion.ShouldBe(DeterministicAssociationScorer.CurrentKernelVersion);
        AssociationPolicyValues.Fingerprint(restoredBaseline.Values)
            .ShouldBe(AssociationPolicyValues.Fingerprint(baselineSnapshot.Values));

        // Re-enable M1Preview, then roll back all the way to revision-zero DefaultM0.
        fixture.Advance();
        SubmitTenantPolicyChange m1EnableAgain = fixture.Proposal(
            "m1-enable-again",
            [new(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: true)],
            evaluation: "eval-m1-again",
            schemaVersion: TenantPolicySchemaVersions.M1Preview);
        fixture.Run = fixture.PassingRun(m1EnableAgain, CorrectionLearnedSignalScorer.CurrentM1KernelVersion);
        (await fixture.ActivateAsync(m1EnableAgain)).ShouldBeNull();

        fixture.Advance();
        SubmitTenantPolicyChange rollbackToDefaultM0 = fixture.Proposal(
            "rollback-default-m0",
            [
                new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: AssociationThresholdPolicySnapshot.DefaultM0High),
                new(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: false),
            ],
            evaluation: "eval-default-m0",
            rollback: AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion,
            schemaVersion: TenantPolicySchemaVersions.M0);
        fixture.Run = fixture.PassingRun(rollbackToDefaultM0, DeterministicAssociationScorer.CurrentKernelVersion);
        (await fixture.ActivateAsync(rollbackToDefaultM0)).ShouldBeNull();
        ImmutableTenantPolicySnapshot restoredDefault = fixture.Workflow.History.Snapshots[^1];
        restoredDefault.SchemaVersion.ShouldBe(TenantPolicySchemaVersions.M0);
        restoredDefault.RollbackSnapshotId.ShouldBe(AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion);
        AssociationPolicyValues.Fingerprint(restoredDefault.Values).ShouldBe(legacyM0Fingerprint);
    }

    private sealed class SingleSnapshotPolicySource(ImmutableTenantPolicySnapshot snapshot) : IAssociationPolicySource
    {
        public ValueTask<AssociationPolicyResolution> ReadAsync(string tenantId, CancellationToken cancellationToken)
            => ValueTask.FromResult(new AssociationPolicyResolution(true, snapshot));
    }

    private static ChatBotRequestContext Actor(string subject, string actorClass = "human", string tenant = Tenant)
        => new(subject, tenant, actorClass, null, ChatBotSurfaceOrigin.Ui, new(new ClaimsIdentity("synthetic")));

    private sealed class Fixture : ISystemClock, IChatBotOwnerAuthorityProvider, IAssociationCalibrationSource,
        IAssociationPolicyAuditAuthority, IAssociationPolicyRuleScopeSource
    {
        internal Fixture()
        {
            Workflow = new(Tenant, this, this, this, this, this);
        }

        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

        internal AssociationPolicyChangeWorkflow Workflow { get; }

        internal AssociationCalibrationRun? Run { get; set; }
        internal bool AuditUnavailable { get; set; }
        internal bool AuditDrift { get; set; }
        internal bool RevokeInitiator { get; set; }
        internal bool RevokeInitiatorTenant { get; set; }
        internal Func<AuditEnvelope, AuditEnvelope>? TransformAudit { get; set; }
        internal bool RefuseApproverProject { get; set; }
        internal string Version { get; set; } = "grant-version";
        internal string CapturedSourceContext { get; set; } = "source-a";
        internal TaskCompletionSource? AuditBarrier { get; set; }

        internal void Advance() => UtcNow = UtcNow.AddSeconds(1);

        internal SubmitTenantPolicyChange Proposal(string id, IReadOnlyList<TenantPolicyValue> changes, string? evaluation = null, string? rollback = null, string? schemaVersion = null)
        {
            var active = Workflow.History.Snapshots.LastOrDefault();
            TenantPolicyChangeSet source = active?.Values ?? new(TenantPolicySchema.DefaultM0Values);
            string[] changed = [.. changes.Select(static value => value.KnobId)];
            TenantPolicyChangeSet next = new([.. source.Values.Where(value => !changed.Contains(value.KnobId)), .. changes]);
            return new("proposal-" + id, active?.SnapshotId ?? AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion,
                "snapshot-" + id, active?.PolicyVersion ?? 0, changed, new(changes), "policy-review", Initiator.SubjectId,
                schemaVersion ?? active?.SchemaVersion ?? TenantPolicySchemaVersions.M0, "test-correlation", AssociationPolicyValues.Fingerprint(source),
                AssociationPolicyValues.Fingerprint(next), rollback, evaluation);
        }

        internal ApproveTenantPolicyChange Approval(SubmitTenantPolicyChange proposal)
            => new(proposal.PolicyChangeId, proposal.ProposedPolicySnapshotId, proposal.ProposedPolicySnapshotId, proposal.SourceVersion,
                proposal.ChangedKnobIds, "independent-approval", proposal.RequesterRef, Approver.SubjectId, proposal.SchemaVersion,
                proposal.CorrelationId, proposal.NewValueFingerprint,
                Workflow.History.Proposals.Single(item => item.Command.PolicyChangeId == proposal.PolicyChangeId).ExpiresAtUtc,
                proposal.RollbackPolicySnapshotId, proposal.EvaluationRunReference, "Reviewed the exact frozen policy.");

        internal AssociationCalibrationRun PassingRun(SubmitTenantPolicyChange proposal, string? scorerVersion = null)
            => AssociationCalibrationRunFixture.Create(Tenant, proposal.EvaluationRunReference!, proposal.NewValueFingerprint,
                proposal.SchemaVersion, scorerVersion ?? DeterministicAssociationScorer.CurrentKernelVersion, UtcNow);

        internal async Task<string?> ActivateAsync(SubmitTenantPolicyChange proposal)
        {
            (await Workflow.SubmitAsync(proposal, Initiator, TestContext.Current.CancellationToken).ConfigureAwait(false)).ShouldBeNull();
            return await Workflow.ApproveAsync(Approval(proposal), Approver, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        public ValueTask<ChatBotOwnerAuthorityEvidence?> GetAuthorityAsync(ChatBotOwnerAuthorityRequest request, CancellationToken token)
        {
            bool refused = request.PrincipalId == Initiator.SubjectId && (RevokeInitiator || RevokeInitiatorTenant && request.Owner == "Tenants") ||
                request.PrincipalId == Approver.SubjectId && request.Owner == "Projects" && RefuseApproverProject;
            return ValueTask.FromResult<ChatBotOwnerAuthorityEvidence?>(new(request, "grant-" + request.PrincipalId, Version,
                UtcNow, UtcNow, UtcNow.AddMinutes(2), !refused, refused));
        }

        public ValueTask<AssociationCalibrationRun?> ResolveAsync(string tenantId, string runReference, CancellationToken token)
            => ValueTask.FromResult(Run);

        public async ValueTask<AssociationPolicyAuditEvidence?> PrepareAsync(AssociationPolicyApprovalIntent intent, CancellationToken token)
        {
            if (AuditBarrier is not null)
            {
                await AuditBarrier.Task.WaitAsync(token).ConfigureAwait(false);
            }

            string reference = "audit-" + intent.ProposalId;
            AuditEnvelope envelope = AssociationPolicyActivationAudit.ExpectedEnvelope(intent, reference, UtcNow);
            return AuditUnavailable ? null : new(AuditDrift ? intent with { ApproverId = "other-approver" } : intent,
                reference, UtcNow, UtcNow.AddMinutes(1), TransformAudit?.Invoke(envelope) ?? envelope);
        }

        public ValueTask<AssociationPolicyRuleScope?> ReadAsync(string tenantId, MailboxRoutingRuleKind kind, string selector, CancellationToken token)
            => ValueTask.FromResult<AssociationPolicyRuleScope?>(new(tenantId, kind, selector, "source-1",
                UtcNow, UtcNow.AddMinutes(1), [new("mailbox-a", CapturedSourceContext, new string('a', 64))]));
    }
}
