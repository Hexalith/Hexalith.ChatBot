using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Tests.Association;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Results;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Operations;

public static class CorrectionPropagationAggregateTests
{
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string TenantId = "tenant-alpha";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const long CorrectionSourceVersion = 3;
    private static readonly DateTimeOffset StartedAt = new(2026, 5, 31, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(false, 20, 10)]
    [InlineData(true, 23, 60)]
    public static void CorrectionCommitsCompleteScopeBeforeStartAndRefusesSubstitution(bool vector, int count, int minutes)
    {
        var state = AssociationAggregateTests.BeginCorrection(vector);
        var frozen = state.CorrectionImpactManifest.ShouldNotBeNull();
        frozen.EstimatedCompletionAtUtc.ShouldBe(frozen.StartedAtUtc.AddMinutes(minutes));
        frozen.Items.Count.ShouldBe(count);
        frozen.Items.Select(item => item.ItemId).Distinct().Count().ShouldBe(count);
        frozen.Items.Count(item => item.Kind == "folder-record").ShouldBe(2);
        frozen.Items.Any(item => item.Kind == "vector-reindex").ShouldBe(vector);
        state.CorrectionPropagationRequiredStoreCount.ShouldBe(count);
        state.CorrectionPropagationCompletedStoreCount.ShouldBe(0);
        state.CorrectionPropagationStartedAtUtc.ShouldBeNull();
        var start = StartCommand(frozen);
        var worker = Envelope(frozen, start);
        foreach (var bad in new[]
        {
            start with { RequiredStoreKeys = CorrectionPropagationStoreKeys.RequiredM0 },
            start with { RequiredStoreKeys = [.. start.RequiredStoreKeys, "foreign"] },
            start with { RequiredStoreKeys = [.. start.RequiredStoreKeys.Skip(1), start.RequiredStoreKeys.Last()] },
            start with { CorrectionId = "other" },
            start with { WorkflowInstanceId = "other" },
            start with { EstimatedCompletionAtUtc = start.EstimatedCompletionAtUtc.AddMinutes(1) },
        })
        {
            GovernedOperationAggregate.Handle(bad, state, worker).IsRejection.ShouldBeTrue();
        }
        GovernedOperationAggregate.Handle(start, state, worker with { TenantId = "other" }).IsRejection.ShouldBeTrue();
        GovernedOperationAggregate.Handle(start, state, Envelope(frozen, start, "unmapped")).IsRejection.ShouldBeTrue();
        Propagate(state, "ack", []);
        GovernedOperationAggregate.Handle(start, state, worker).IsNoOp.ShouldBeTrue();
        state.CorrectionPropagationCompletedStoreCount.ShouldBe(1);
        state.CorrectionPropagationRequiredStores.SetEquals(frozen.StoreKeys).ShouldBeTrue();
    }

    [Fact]
    public static void OnlyTheFrozenActorMaySubmitAVersionedAuditedReceipt()
    {
        var state = AssociationAggregateTests.BeginCorrection(true);
        Propagate(state, "start", []);
        var frozen = state.CorrectionImpactManifest!;
        var item = frozen.Items.First();
        var ack = AckCommand(frozen, item, state.LastAppliedSourceVersion);
        var owner = Envelope(frozen, ack, item.ActorId);
        var proof = ack.ImpactProof!;
        foreach (var invalid in new[]
        {
            ack with { ImpactProof = null },
            ack with { ImpactProof = proof with { EvidenceDigest = "" } },
            ack with { ImpactProof = proof with { AuditDigest = "missing" } },
            ack with { ImpactProof = proof with { ObservedAtUtc = proof.ObservedAtUtc.AddSeconds(1) } },
            ack with { ImpactProof = TestCorrectionImpactInventory.Record(frozen, item, state.LastAppliedSourceVersion,
                item.ActorId, ack with { ImpactProof = null }, observed: frozen.EstimatedCompletionAtUtc.AddSeconds(1)) },
            ack with { ImpactProof = proof with { AuditDigest = AssociationRoutingAudit.Digest("unrelated") } },
            ack with { ImpactProof = proof with { EvidenceDigest = AssociationRoutingAudit.Digest("unrelated") } },
            ack with { CompletedAtUtc = ack.CompletedAtUtc.AddSeconds(1) },
            ack with { ImpactProof = proof with { ExpectedRevision = proof.ExpectedRevision - 1 } },
            ack with { ImpactProof = proof with { ItemId = frozen.Items[1].ItemId } },
            ack with { ImpactProof = proof with { OperationId = "other" } },
            ack with { ImpactProof = proof with { OldSourceVersion = 1 } },
            ack with { ImpactProof = proof with { NewSourceVersion = 4 } },
            ack with { Outcome = "cannot-repair" },
            ack with { StoreKey = "other" },
            ack with { Outcome = "failed", FailureReasonCode = "user@domain" },
            ack with { PriorProjectId = "other" },
            ack with { CorrectedProjectId = "other" },
            ack with { CompletedAtUtc = ack.StartedAtUtc.AddSeconds(-1) },
        })
        {
            GovernedOperationAggregate.Handle(invalid, state, owner).IsRejection.ShouldBeTrue();
        }
        foreach (var invalid in new[]
        {
            owner with { TenantId = "other" }, owner with { AggregateId = "other" }, owner with { CorrelationId = "other" },
            owner with { UserId = "other" }, owner with { Extensions = null },
        })
        {
            GovernedOperationAggregate.Handle(ack, state, invalid).IsRejection.ShouldBeTrue();
        }
        foreach (string impostor in new[] { "other-owner", "projection", CorrectionImpactManifest.Coordinator })
        {
            var spoof = ack with { ImpactProof = proof with { ActorId = impostor } };
            GovernedOperationAggregate.Handle(spoof, state, Envelope(frozen, spoof, impostor)).IsRejection.ShouldBeTrue();
        }
        var effect = frozen.Items.First(item => item.Kind == "sent-mail");
        var falseRepair = AckCommand(frozen, effect, state.LastAppliedSourceVersion) with { Outcome = "success" };
        GovernedOperationAggregate.Handle(falseRepair, state, Envelope(frozen, falseRepair, effect.ActorId)).IsRejection.ShouldBeTrue();
        state.CorrectionAttempts.ShouldBeEmpty();
        state.CorrectionPropagationCompletedStoreCount.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void RetriesRetainFailuresAndLastOwnerCompletesExactlyOnceWithP2History(bool vector)
    {
        var state = AssociationAggregateTests.BeginCorrection(vector);
        List<IEventPayload> history = [];
        Propagate(state, "failure", history);
        var frozen = state.CorrectionImpactManifest!;
        state.CorrectionPropagationCompletedStoreCount.ShouldBe(0);
        var failure = state.CorrectionAttempts.Single();
        var firstItem = frozen.Items.First();
        var now = frozen.EstimatedCompletionAtUtc.AddSeconds(5);
        var late = AckCommand(frozen, firstItem, state.LastAppliedSourceVersion, now);
        GovernedOperationAggregate.Handle(late, state, Envelope(frozen, late, firstItem.ActorId)).IsRejection.ShouldBeTrue();
        var delay = DelayCommand(frozen);
        var worker = Envelope(frozen, delay);
        GovernedOperationAggregate.Handle(delay with { DelayedAtUtc = frozen.EstimatedCompletionAtUtc }, state, worker).IsRejection.ShouldBeTrue();
        GovernedOperationAggregate.Handle(delay with { AuditDigest = null }, state, worker).IsRejection.ShouldBeTrue();
        GovernedOperationAggregate.Handle(delay, state, worker with { TenantId = "elsewhere" }).IsRejection.ShouldBeTrue();
        var delayed = GovernedOperationAggregate.Handle(delay, state, worker).Events.Single()
            .ShouldBeOfType<MailboxAssociationCorrectionPropagationDelayed>();
        state.Apply(delayed);
        delayed.Severity.ShouldBe("P2");
        delayed.IncidentId.ShouldBe(frozen.IncidentId);
        GovernedOperationAggregate.Handle(delay, state, worker).IsNoOp.ShouldBeTrue();
        state.AssociationLifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
        var complete = new CompleteMailboxAssociationCorrectionPropagation(frozen.AssociationId, frozen.CorrectionId,
            frozen.WorkflowInstanceId, frozen.SourceVersion, now, CorrectionPropagationStatuses.Complete,
            DaprCorrectionPropagationCoordinator.SchemaVersion);
        foreach (var item in frozen.Items)
        {
            GovernedOperationAggregate.Handle(complete, state, Envelope(frozen, complete)).IsRejection.ShouldBeTrue();
            state.AssociationLifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
            var ack = AckCommand(frozen, item, state.LastAppliedSourceVersion, now);
            var owner = Envelope(frozen, ack, item.ActorId);
            var result = GovernedOperationAggregate.Handle(ack, state, owner);
            bool last = item == frozen.Items.Last();
            result.Events.Count.ShouldBe(last ? 2 : 1);
            var receipt = result.Events[0].ShouldBeOfType<MailboxAssociationCorrectionStoreInvalidated>();
            if (last)
            {
                var completed = result.Events[1].ShouldBeOfType<MailboxAssociationCorrectionPropagationCompleted>();
                completed.CompletedStoreKeys.ShouldBe(frozen.StoreKeys.Order(StringComparer.Ordinal).ToArray());
                state.Apply(completed);
                state.AssociationLifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
                // Simulate a broken replay missing a receipt. A standalone completion cannot release context.
                var refreshed = AckCommand(frozen, item, state.LastAppliedSourceVersion, now);
                result = GovernedOperationAggregate.Handle(refreshed, state, Envelope(frozen, refreshed, item.ActorId));
                ack = refreshed;
                owner = Envelope(frozen, refreshed, item.ActorId);
            }
            ApplyReceipts(result, state, history);
            GovernedOperationAggregate.Handle(ack, state, owner).IsNoOp.ShouldBeTrue();
            var overwrite = AckCommand(frozen, item, state.LastAppliedSourceVersion, now.AddMinutes(1));
            GovernedOperationAggregate.Handle(overwrite, state, Envelope(frozen, overwrite, item.ActorId)).IsRejection.ShouldBeTrue();
        }

        state.AssociationLifecycleState.ShouldBe(LifecycleState.Corrected);
        state.CorrectionPropagationCompletedStoreCount.ShouldBe(frozen.Items.Count);
        state.CorrectionIncident.ShouldBe(delayed);
        state.CorrectionAttempts.First().ShouldBe(failure);
        state.CorrectionAttempts.Count.ShouldBe(frozen.Items.Count + 1);
        state.CorrectionAttempts.Select(a => a.Outcome).Distinct().ShouldBe(
            ["failed", "success", "contained", "compensation-required", "cannot-repair"], ignoreOrder: true);
        history.OfType<MailboxAssociationCorrectionPropagationCompleted>().ShouldHaveSingleItem();
    }

    [Fact]
    public static void LateStartCannotEraseAnAuditedIncident()
    {
        var state = AssociationAggregateTests.BeginCorrection(false);
        var frozen = state.CorrectionImpactManifest!;
        var delay = DelayCommand(frozen);
        state.Apply(GovernedOperationAggregate.Handle(delay, state, Envelope(frozen, delay)).Events.Single()
            .ShouldBeOfType<MailboxAssociationCorrectionPropagationDelayed>());
        Propagate(state, "start", []);
        state.CorrectionPropagationWorkflowInstanceId.ShouldBe(frozen.WorkflowInstanceId);
        state.AssociationLifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
        state.CorrectionIncident.ShouldNotBeNull().Severity.ShouldBe("P2");
    }

    [Fact]
    public static void HistoricalEventsStillReplayButCannotAuthorizeNewProgress()
    {
        var state = CorrectedState();
        var keys = CorrectionPropagationStoreKeys.RequiredM0;
        var start = new StartMailboxAssociationCorrectionPropagation(AssociationId, IntakeId, CorrectionId(), WorkflowId(),
            "project-001", "project-002", keys, CorrectionSourceVersion, StartedAt, StartedAt.AddMinutes(10),
            "operations", "wait-for-propagation", DaprCorrectionPropagationCoordinator.SchemaVersion);
        GovernedOperationAggregate.Handle(start, state, Envelope(nameof(StartMailboxAssociationCorrectionPropagation))).IsRejection.ShouldBeTrue();
        state.Apply(new MailboxAssociationCorrectionPropagationStarted(AssociationId, IntakeId, TenantId, "mailbox-001",
            "conversation-001", "thread-001", CorrectionId(), WorkflowId(), start.PriorProjectId, start.CorrectedProjectId,
            keys, StartedAt, start.EstimatedCompletionAtUtc, start.ResponsibleOwnerRole, start.NextSafeAction,
            "metadata_only", "collaboration_input", CorrectionSourceVersion, start.SchemaVersion, CorrelationId));
        foreach (string key in keys)
        {
            var ack = new AcknowledgeMailboxAssociationCorrectionStoreInvalidated(AssociationId, CorrectionId(), WorkflowId(), key,
                CorrectionSourceVersion, start.PriorProjectId, start.CorrectedProjectId, StartedAt, StartedAt.AddSeconds(5),
                "success", null, "metadata_only", "collaboration_input", start.SchemaVersion);
            GovernedOperationAggregate.Handle(ack, state, Envelope(nameof(AcknowledgeMailboxAssociationCorrectionStoreInvalidated)))
                .IsRejection.ShouldBeTrue();
            state.Apply(new MailboxAssociationCorrectionStoreInvalidated(AssociationId, IntakeId, TenantId, "mailbox-001",
                "conversation-001", "thread-001", CorrectionId(), key, WorkflowId(), CorrectionSourceVersion,
                start.PriorProjectId, start.CorrectedProjectId, StartedAt, ack.CompletedAtUtc, "success", null,
                ack.RedactionState, ack.RetentionClass, ack.SchemaVersion, CorrelationId));
        }
        var complete = new CompleteMailboxAssociationCorrectionPropagation(AssociationId, CorrectionId(), WorkflowId(),
            CorrectionSourceVersion, StartedAt.AddMinutes(1), CorrectionPropagationStatuses.Complete, start.SchemaVersion);
        GovernedOperationAggregate.Handle(complete, state, Envelope(nameof(CompleteMailboxAssociationCorrectionPropagation))).IsRejection.ShouldBeTrue();
        state.Apply(new MailboxAssociationCorrectionPropagationCompleted(AssociationId, IntakeId, TenantId, "mailbox-001",
            "conversation-001", "thread-001", CorrectionId(), WorkflowId(), CorrectionSourceVersion, start.PriorProjectId,
            start.CorrectedProjectId, keys, complete.CompletedAtUtc, complete.DownstreamImpactStatus, "metadata_only",
            "collaboration_input", start.SchemaVersion, CorrelationId));
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Corrected);
    }

    /// <summary>Reuses the real aggregate and serialized receipts in projection test histories.</summary>
    internal static void Propagate(GovernedOperationState state, string transition, List<IEventPayload> history)
    {
        var frozen = state.CorrectionImpactManifest.ShouldNotBeNull();
        var start = StartCommand(frozen);
        var started = GovernedOperationAggregate.Handle(start, state, Envelope(frozen, start))
            .Events.Single().ShouldBeOfType<MailboxAssociationCorrectionPropagationStarted>();
        state.Apply(started);
        history.Add(started);
        if (transition == "start") { return; }
        foreach (var item in frozen.Items)
        {
            bool failed = transition == "failure";
            var ack = AckCommand(frozen, item, state.LastAppliedSourceVersion, failed: failed);
            var result = GovernedOperationAggregate.Handle(ack, state, Envelope(frozen, ack, ack.ImpactProof!.ActorId));
            ApplyReceipts(result, state, history);
            if (transition != "completion") { break; }
        }
        if (transition == "delay")
        {
            var delay = DelayCommand(frozen);
            var delayed = GovernedOperationAggregate.Handle(delay, state, Envelope(frozen, delay)).Events.Single()
                .ShouldBeOfType<MailboxAssociationCorrectionPropagationDelayed>();
            state.Apply(delayed);
            history.Add(delayed);
        }
    }

    private static void ApplyReceipts(DomainResult result, GovernedOperationState state, List<IEventPayload> history)
    {
        result.IsSuccess.ShouldBeTrue();
        foreach (var receipt in result.Events)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(receipt, receipt.GetType());
            if (receipt is MailboxAssociationCorrectionStoreInvalidated)
            {
                state.Apply(JsonSerializer.Deserialize<MailboxAssociationCorrectionStoreInvalidated>(bytes)!);
            }
            else
            {
                state.Apply(JsonSerializer.Deserialize<MailboxAssociationCorrectionPropagationCompleted>(bytes)!);
            }
            history.Add(receipt);
        }
    }

    /// <summary>Creates a start matching the full scope and unmodified deadline.</summary>
    internal static StartMailboxAssociationCorrectionPropagation StartCommand(CorrectionImpactManifest frozen)
        => new(frozen.AssociationId, frozen.IntakeId, frozen.CorrectionId, frozen.WorkflowInstanceId, frozen.PriorProjectId,
            frozen.CorrectedProjectId, frozen.StoreKeys, frozen.SourceVersion, frozen.StartedAtUtc, frozen.EstimatedCompletionAtUtc,
            "operations", "wait-for-propagation", DaprCorrectionPropagationCoordinator.SchemaVersion);

    private static DelayMailboxAssociationCorrectionPropagation DelayCommand(CorrectionImpactManifest frozen)
    {
        DateTimeOffset delayedAt = frozen.EstimatedCompletionAtUtc.AddSeconds(1);
        return new(frozen.AssociationId, frozen.CorrectionId, frozen.WorkflowInstanceId, frozen.SourceVersion,
            delayedAt, "operations", "escalate-to-operations",
            "deadline_missed", DaprCorrectionPropagationCoordinator.SchemaVersion)
        {
            AuditDigest = CorrectionImpactProof.DelayAuditDigest(
                frozen.TenantId, frozen.AssociationId, frozen.CorrectionId, frozen.IncidentId,
                "deadline_missed", frozen.CorrelationId, delayedAt),
        };
    }

    private static AcknowledgeMailboxAssociationCorrectionStoreInvalidated AckCommand(CorrectionImpactManifest frozen,
        CorrectionImpactItem item, long revision, DateTimeOffset? started = null, bool failed = false)
    {
        string outcome = failed ? "failed" : item.Kind switch
        {
            "sent-mail" => "cannot-repair",
            "executed-action" => "compensation-required",
            "external-effect" or "tool-effect" or "file-disclosure" => "contained",
            _ => "success",
        };
        DateTimeOffset time = started ?? frozen.StartedAtUtc;
        AcknowledgeMailboxAssociationCorrectionStoreInvalidated ack = new(
            frozen.AssociationId, frozen.CorrectionId, frozen.WorkflowInstanceId, item.StoreKey,
            frozen.SourceVersion, frozen.PriorProjectId, frozen.CorrectedProjectId, time, time.AddSeconds(1),
            outcome, failed ? "retry" : null, "metadata_only", "collaboration_input", DaprCorrectionPropagationCoordinator.SchemaVersion);
        return ack with
        {
            ImpactProof = TestCorrectionImpactInventory.Record(frozen, item, revision,
                failed ? CorrectionImpactManifest.Coordinator : item.ActorId, ack),
        };
    }

    /// <summary>Creates an owner or workflow delivery bound to the committed generation.</summary>
    internal static CommandEnvelope Envelope(CorrectionImpactManifest frozen, object command,
        string actor = CorrectionImpactManifest.Coordinator)
    {
        bool workflow = actor == CorrectionImpactManifest.Coordinator;
        return new(AssociationRoutingAudit.Digest(command), frozen.TenantId, "chatbot", frozen.AssociationId,
            command.GetType().Name, JsonSerializer.SerializeToUtf8Bytes(command, command.GetType()), frozen.CorrelationId,
            frozen.OperationId, actor, new()
            {
                ["actorId"] = actor,
                ["actorType"] = workflow ? "system" : "service",
                ["surfaceOrigin"] = workflow ? "workflow" : "worker",
                ["workflowInstanceId"] = frozen.WorkflowInstanceId,
            });
    }

    private static GovernedOperationState CorrectedState()
    {
        GovernedOperationState state = new();
        state.Apply(new MailboxEmailAssociatedToProject(
            AssociationId,
            IntakeId,
            TenantId,
            "project-001",
            "Project One",
            "mailbox-001",
            "conversation-001",
            "thread-001",
            [new AssociationEvidenceReference("mailbox:project", "fingerprint-1", "ProjectSignal")],
            [],
            0.91,
            AssociationThresholdBand.Auto,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            "association-thresholds.m0.default.v1",
            "association-deterministic.kernel.m0.v1",
            StartedAt.AddMinutes(-5),
            "metadata_only",
            "collaboration_input",
            1,
            "chatbot.association-event.v1",
            CorrelationId,
            "actor-alpha",
            "human",
            "associate",
            "ui",
            StartedAt.AddMinutes(-4)));
        state.Apply(new MailboxEmailAssociationCorrected(
            AssociationId,
            IntakeId,
            TenantId,
            "actor-alpha",
            "human",
            "mailbox-001",
            "conversation-001",
            "thread-001",
            AssociationCorrectionKind.ProjectReassignment,
            "project-001",
            "project-002",
            "Project Two",
            AssociationId,
            AssociationId,
            ["project-001", "project-002"],
            [new AssociationEvidenceReference("association:correction", "fingerprint-1", "association-correction")],
            [],
            0.91,
            AssociationThresholdBand.Auto,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            "association-thresholds.m0.default.v1",
            "association-deterministic.kernel.m0.v1",
            StartedAt.AddMinutes(-5),
            StartedAt,
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            CorrectionSourceVersion,
            "chatbot.association-correction-command.v1",
            CorrelationId,
            "ui",
            "Safe metadata correction.",
            "metadata_only",
            "association-thresholds.m0.default.v1",
            CorrectionPropagationStatuses.Pending));
        return state;
    }

    /// <summary>Once a manifest generation is applied, a subsequent manifest-less event cannot revert to legacy fallback completion.</summary>
    [Fact]
    public static void PostManifestLegacyShapedCorrectionCannotResetManifestRequirement()
    {
        var state = AssociationAggregateTests.BeginCorrection(false);
        var frozen = state.CorrectionImpactManifest.ShouldNotBeNull();

        long nextVersion = frozen.SourceVersion + 1;
        string nextCorrectionId = DaprCorrectionPropagationCoordinator.CorrectionIdFor(frozen.AssociationId, nextVersion);
        string nextWorkflowId = DaprCorrectionPropagationCoordinator.WorkflowInstanceIdFor(frozen.TenantId, frozen.AssociationId, nextCorrectionId, nextVersion);
        state.Apply(new MailboxEmailAssociationCorrected(
            frozen.AssociationId, frozen.IntakeId, frozen.TenantId, "actor-alpha", "human", "mailbox-001", "conversation-001", "thread-001",
            AssociationCorrectionKind.ProjectReassignment, frozen.CorrectedProjectId, "project-003", "Project Three",
            frozen.AssociationId, frozen.AssociationId, [frozen.CorrectedProjectId, "project-003"],
            [new AssociationEvidenceReference("association:correction", "fingerprint-2", "association-correction")],
            [], 0.91, AssociationThresholdBand.Auto, [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            "association-thresholds.m0.default.v1", "association-deterministic.kernel.m0.v1",
            StartedAt.AddMinutes(-5), StartedAt.AddMinutes(1), "m365-mailbox-intake", "metadata_only", "collaboration_input",
            nextVersion, "chatbot.association-correction-command.v1", frozen.CorrelationId, "ui",
            "Legacy-shaped post-manifest event.", "metadata_only", "association-thresholds.m0.default.v1",
            CorrectionPropagationStatuses.Pending)
        {
            CorrectionId = nextCorrectionId,
            ImpactManifest = null,
            DecisionAudit = null,
        });

        state.CorrectionImpactManifest.ShouldBeNull();
        state.Apply(new MailboxAssociationCorrectionPropagationStarted(
            frozen.AssociationId, frozen.IntakeId, frozen.TenantId, "mailbox-001", "conversation-001", "thread-001",
            nextCorrectionId, nextWorkflowId, frozen.CorrectedProjectId, "project-003",
            ["association-routing"], StartedAt.AddMinutes(1), StartedAt.AddMinutes(11),
            "operations", "wait-for-propagation", "metadata_only", "collaboration_input",
            nextVersion, DaprCorrectionPropagationCoordinator.SchemaVersion, frozen.CorrelationId));
        state.CorrectionPropagationWorkflowInstanceId.ShouldBeNull();
        state.Apply(new MailboxAssociationCorrectionPropagationCompleted(
            frozen.AssociationId, frozen.IntakeId, frozen.TenantId, "mailbox-001", "conversation-001", "thread-001",
            nextCorrectionId, nextWorkflowId, nextVersion, frozen.CorrectedProjectId, "project-003",
            ["association-routing"], StartedAt.AddMinutes(2), CorrectionPropagationStatuses.Complete,
            "metadata_only", "collaboration_input", DaprCorrectionPropagationCoordinator.SchemaVersion, frozen.CorrelationId));
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Correcting);
        state.CorrectionPropagationCompletedAtUtc.ShouldBeNull();
    }

    /// <summary>Manifest P2 delay commands and replayed events must bind to the canonical UTC P2 audit envelope.</summary>
    [Fact]
    public static void DelayRequiresCanonicalAuditDigestAndUtcOffset()
    {
        var state = AssociationAggregateTests.BeginCorrection(false);
        var frozen = state.CorrectionImpactManifest.ShouldNotBeNull();

        DelayMailboxAssociationCorrectionPropagation valid = DelayCommand(frozen);
        DelayMailboxAssociationCorrectionPropagation forgedDigest = valid with { AuditDigest = new string('d', 64) };
        DelayMailboxAssociationCorrectionPropagation nonUtc = valid with
        {
            DelayedAtUtc = valid.DelayedAtUtc.ToOffset(TimeSpan.FromHours(2)),
        };

        GovernedOperationAggregate.Handle(forgedDigest, state, Envelope(frozen, forgedDigest)).IsRejection.ShouldBeTrue();
        GovernedOperationAggregate.Handle(nonUtc, state, Envelope(frozen, nonUtc)).IsRejection.ShouldBeTrue();

        state.Apply(new MailboxAssociationCorrectionPropagationDelayed(
            frozen.AssociationId, frozen.IntakeId, frozen.TenantId, "mailbox-001", "conversation-001", "thread-001",
            frozen.CorrectionId, frozen.WorkflowInstanceId, frozen.SourceVersion, frozen.PriorProjectId, frozen.CorrectedProjectId,
            valid.DelayedAtUtc, valid.ResponsibleOwnerRole, valid.NextSafeAction, valid.ReasonCode,
            "metadata_only", "collaboration_input", valid.SchemaVersion, frozen.CorrelationId)
        {
            IncidentId = frozen.IncidentId,
            Severity = "P2",
            AuditDigest = new string('d', 64),
        });
        state.CorrectionIncident.ShouldBeNull();
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Correcting);

        DomainResult accepted = GovernedOperationAggregate.Handle(valid, state, Envelope(frozen, valid));
        accepted.IsSuccess.ShouldBeTrue();
        state.Apply(accepted.Events.OfType<MailboxAssociationCorrectionPropagationDelayed>().ShouldHaveSingleItem());
        state.CorrectionIncident.ShouldNotBeNull();
        state.AssociationLifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
    }

    /// <summary>RecordAsync rejects non-UTC ObservedAtUtc before audit write and normalizes delivery timestamps to UTC.</summary>
    [Fact]
    public static async Task CorrectionImpactProofRecordAsyncRejectsNonUtcObservedAtAndNormalizesDeliveryTimestamps()
    {
        var token = TestContext.Current.CancellationToken;
        var frozen = TestCorrectionImpactInventory.Manifest(TenantId, AssociationId, IntakeId, CorrectionId(),
            "project-001", "project-002", "01ARZ3NDEKTSV4RRFFQ69G5FAX", CorrelationId, CorrectionSourceVersion, StartedAt);
        var item = frozen.Items[0];
        var audit = new Hexalith.ChatBot.Server.Gateway.Stages.InMemoryAuditWriter();
        DateTimeOffset startedPlus2 = StartedAt.ToOffset(TimeSpan.FromHours(2));
        DateTimeOffset completedPlus2 = StartedAt.AddSeconds(5).ToOffset(TimeSpan.FromHours(2));
        var delivery = new AcknowledgeMailboxAssociationCorrectionStoreInvalidated(
            frozen.AssociationId, frozen.CorrectionId, frozen.WorkflowInstanceId, item.StoreKey, frozen.SourceVersion,
            frozen.PriorProjectId, frozen.CorrectedProjectId, startedPlus2, completedPlus2,
            "success", null, "metadata_only", "collaboration_input", DaprCorrectionPropagationCoordinator.SchemaVersion);

        string evidenceDigest = AssociationRoutingAudit.Digest("owner-evidence");
        var nonUtcProof = new CorrectionImpactProof(item.ItemId, frozen.OperationId, frozen.SourceVersion + 1,
            item.SourceVersion, frozen.SourceVersion, item.ActorId, evidenceDigest, string.Empty)
        {
            ObservedAtUtc = completedPlus2,
        };
        (await nonUtcProof.RecordAsync(audit, frozen, delivery, token)).ShouldBeNull();
        audit.Envelopes.ShouldBeEmpty();

        var utcProof = nonUtcProof with { ObservedAtUtc = completedPlus2.ToUniversalTime() };
        var recorded = await utcProof.RecordAsync(audit, frozen, delivery, token);
        recorded.ShouldNotBeNull();
        audit.Envelopes.ShouldHaveSingleItem();
        recorded.Matches(
            item.ItemId, frozen.OperationId, frozen.SourceVersion + 1, item.SourceVersion, frozen.SourceVersion,
            item.RequiredOutcome, delivery.Outcome, delivery.FailureReasonCode,
            AssociationRoutingAudit.Digest(item.ActorId), item.Kind, frozen.TenantId, frozen.AssociationId,
            frozen.CorrelationId, frozen.InventoryDigest,
            startedPlus2.ToUniversalTime(), completedPlus2.ToUniversalTime()).ShouldBeTrue();
    }

    private static string CorrectionId()
        => DaprCorrectionPropagationCoordinator.CorrectionIdFor(AssociationId, CorrectionSourceVersion);

    private static string WorkflowId()
        => DaprCorrectionPropagationCoordinator.WorkflowInstanceIdFor(TenantId, AssociationId, CorrectionId(), CorrectionSourceVersion);

    private static CommandEnvelope Envelope(string commandType)
        => new(
            MessageId: $"{AssociationId}:{commandType}",
            TenantId,
            Domain: "chatbot",
            AggregateId: AssociationId,
            CommandType: commandType,
            Payload: [],
            CorrelationId,
            CausationId: null,
            UserId: "actor-alpha",
            Extensions: null);
}
