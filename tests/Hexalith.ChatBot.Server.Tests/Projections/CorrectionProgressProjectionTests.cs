using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Tests.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Association;
using Hexalith.ChatBot.Server.Tests.Gateway.Status;
using Hexalith.ChatBot.Server.Tests.Operations;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Projections;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using Coordinator = Hexalith.ChatBot.Server.Lifecycle.Workflows.DaprCorrectionPropagationCoordinator;

namespace Hexalith.ChatBot.Server.Tests.Projections;

/// <summary>Exercises the SDK replay and the persisted, tenant-scoped routing and Project views.</summary>
public sealed class CorrectionProgressProjectionTests
{
    /// <summary>Delivery of the last authenticated receipt reconciles only this workflow, even after it stopped.</summary>
    [Theory]
    [InlineData("matching")]
    [InlineData("wrong-workflow")]
    [InlineData("wrong-operation")]
    [InlineData("wrong-tenant")]
    public async Task LateOwnerCompletionReconcilesOnlyItsOperation(string binding)
    {
        var harness = new CorrectionPropagationHarness { FalseSuccess = "association-routing" };
        var request = harness.Request;
        var token = TestContext.Current.CancellationToken;
        (await CorrectionPropagationWorkflowRunner.RunAsync(request, harness)).Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        var delayed = (await harness.Status.TryGetAsync(request.TenantId, request.OperationId, token)).ShouldNotBeNull();
        delayed.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        var record = binding switch
        {
            "wrong-tenant" => delayed with { TenantId = "tenant-other" },
            "wrong-operation" => delayed with { CommandId = request.AssociationId },
            "wrong-workflow" => delayed with { WorkflowInstanceId = "other" },
            _ => delayed,
        };
        var store = new InMemoryOperationStatusStore();
        await store.UpsertAsync(record, token);
        var associations = new InMemoryAssociationProjectionStore();
        using var services = new ServiceCollection().AddSingleton<IOperationStatusStore>(store).BuildServiceProvider();
        var handler = ActivatorUtilities.CreateInstance<AssociationProjectionHandler>(services, associations, harness);
        var sdk = new ChatBotDomainProjectionHandler(null!, null!, handler, null!, null!, null!, null!, null!);
        void Project() => _ = sdk.Project(new(request.TenantId, "chatbot", request.AssociationId, harness.History));
        Project();
        (await associations.GetAsync(request.TenantId, request.AssociationId, token))!.LifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
        harness.FalseSuccess = null;
        harness.UtcNow = harness.UtcNow.AddSeconds(1);
        (await harness.CallStoreAsync(new(request, "association-routing", harness.UtcNow, Attempt: 20))).Confirmed.ShouldBeTrue();
        Project();
        (await associations.GetAsync(request.TenantId, request.AssociationId, token))!.LifecycleState.ShouldBe(LifecycleState.Corrected);
        var final = (await store.TryGetAsync(record.TenantId, record.OperationId, token)).ShouldNotBeNull();
        final.WorkflowStatus.ShouldBe(binding == "matching" ? CorrectionPropagationWorkflowStatuses.Completed : delayed.WorkflowStatus);
        if (binding == "matching")
        {
            final.CompletionStatus.ShouldBe(OperationStatusRecord.Completed);
            final.WorkflowLastFailureCode.ShouldBeNull();
            final.AuditStatus.ShouldBe(delayed.AuditStatus);
        }
        harness.UtcNow = harness.UtcNow.AddMinutes(1);
        Project();
        JsonSerializer.Serialize(await store.TryGetAsync(record.TenantId, record.OperationId, token)).ShouldBe(JsonSerializer.Serialize(final));
    }

    /// <summary>Prior completed generations require every historical project grant independently of today's status.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("project-legacy")]
    public async Task RoutingHistoryRestoresPriorAttemptsWithoutExposingPrivateOwnerEvidence(string? legacyProject)
    {
        var token = TestContext.Current.CancellationToken;
        var harness = new CorrectionPropagationHarness(legacyProject: legacyProject) { PoisonUntilDelayed = "association-routing" };
        var first = harness.Manifest;
        (await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, harness)).Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        var events = harness.History;
        var current = TestCorrectionImpactInventory.Manifest(first.TenantId, first.AssociationId, first.IntakeId,
            Coordinator.CorrectionIdFor(first.AssociationId, events.Length + 1), first.CorrectedProjectId, "project-latest",
            "01ARZ3NDEKTSV4RRFFQ69G5FA1", "01ARZ3NDEKTSV4RRFFQ69G5FA2", events.Length + 1, harness.UtcNow);
        var generation = events[first.SourceVersion - 1];
        var prior = JsonSerializer.Deserialize<MailboxEmailAssociationCorrected>(generation.Payload, JsonSerializerOptions.Web)!;
        var next = prior with
        {
            PriorProjectId = current.PriorProjectId, CorrectedProjectId = current.CorrectedProjectId,
            CandidateProjectIds = [current.PriorProjectId, current.CorrectedProjectId],
            CorrectionId = current.CorrectionId, SourceVersion = current.SourceVersion,
            CorrelationId = current.CorrelationId, CorrectedAt = harness.UtcNow, ImpactManifest = current,
            DecisionAudit = prior.DecisionAudit! with
            {
                EnvelopeId = current.OperationId, CorrelationId = current.CorrelationId,
                ExpectedRevision = events.Length, CheckedAt = harness.UtcNow, ExpiresAt = harness.UtcNow.AddMinutes(1),
                DecisionSlotId = Hexalith.ChatBot.Contracts.Identities.AssociationDecisionSlot.ForRound(first.AssociationId, events.Length),
                ImpactManifestDigest = current.InventoryDigest,
            },
        };
        events = [.. events, generation with { Payload = JsonSerializer.SerializeToUtf8Bytes(next, JsonSerializerOptions.Web),
            SequenceNumber = current.SourceVersion, CorrelationId = current.CorrelationId, MessageId = "next" }];
        var associations = new InMemoryAssociationProjectionStore();
        var handler = new AssociationProjectionHandler(associations, harness);
        var sdk = new ChatBotDomainProjectionHandler(null!, null!, handler, null!, null!, null!, null!, null!);
        _ = sdk.Project(new(first.TenantId, "chatbot", first.AssociationId, events));
        var source = new MailboxAssociationProjectionTestSource([]);
        source.SetAssociationEvent(first.AssociationId, events[0], events[1..]);
        var clock = new TrustedAuthorityClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var query = new AssociationRoutingStatusQueryHandler(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            TrustedAuthorityFixture.Authorizer(clock, owner), associations, mailboxSource: new(source), clock: clock);
        var envelope = new Hexalith.EventStore.Contracts.Queries.QueryEnvelope(first.TenantId, "chatbot", first.AssociationId,
            query.QueryType, JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(first.AssociationId, null)),
            current.CorrelationId, "actor-alpha");
        var result = await query.ExecuteAsync(envelope, token);
        result.Success.ShouldBeTrue();
        var status = JsonSerializer.Deserialize<AssociationRoutingStatus>(result.PayloadBytes!, JsonSerializerOptions.Web)!;
        status.OperationId.ShouldBe(current.OperationId);
        var entry = status.CorrectionHistory.ShouldNotBeNull().ShouldHaveSingleItem();
        entry.OperationId.ShouldBe(first.OperationId);
        entry.CorrelationId.ShouldBe(first.CorrelationId);
        entry.AssociationId.ShouldBe(first.AssociationId);
        entry.CorrectionId.ShouldBe(first.CorrectionId);
        entry.PriorProjectId.ShouldBe(first.PriorProjectId);
        entry.CorrectedProjectId.ShouldBe(first.CorrectedProjectId);
        entry.EstimatedCompletionAtUtc.ShouldBe(first.EstimatedCompletionAtUtc);
        entry.Progress.Incidents.ShouldHaveSingleItem().Severity.ShouldBe("P2");
        entry.Progress.CompletedAtUtc.ShouldNotBeNull();
        entry.Progress.Items.Select(item => item.ItemId).ShouldBe(first.Items.Select(item => item.ItemId));
        entry.Progress.Items.ShouldContain(item => item.State == "contained");
        entry.Progress.Items[0].Attempts.Select(a => a.Outcome).ShouldBe(["failed", "failed", "failed", "failed", "failed", "success"]);
        var json = System.Text.Encoding.UTF8.GetString(result.PayloadBytes!);
        foreach (var forbidden in new[] { first.InventoryDigest, "owner-ChatBot", "folder-record-0", "auditDigest", "failureReasonCode" })
        {
            json.ShouldNotContain(forbidden);
        }
        foreach (var project in new[] { first.PriorProjectId, legacyProject }.OfType<string>())
        {
            owner.Allows = request => request.Owner != "Projects" || request.ResourceId != project;
            result = await query.ExecuteAsync(envelope, token);
            result.Success.ShouldBeTrue();
            var restricted = System.Text.Encoding.UTF8.GetString(result.PayloadBytes!);
            restricted.ShouldContain(current.OperationId);
            restricted.ShouldNotContain(first.OperationId);
            restricted.ShouldNotContain(project);
            JsonSerializer.Deserialize<AssociationRoutingStatus>(restricted, JsonSerializerOptions.Web)!.CorrectionHistory.ShouldBeNull();
        }
        if (legacyProject is not null)
        {
            // A missing inventory with a committed digest is malformed, never a legacy exemption.
            owner.Allows = _ => true;
            var legacy = JsonSerializer.Deserialize<MailboxEmailAssociationCorrected>(events[1].Payload, JsonSerializerOptions.Web)!;
            var damaged = legacy with { DecisionAudit = legacy.DecisionAudit! with { ImpactManifestDigest = first.InventoryDigest } };
            events[1] = events[1] with { Payload = JsonSerializer.SerializeToUtf8Bytes(damaged, JsonSerializerOptions.Web) };
            source.SetAssociationEvent(first.AssociationId, events[0], events[1..]);
            result = await query.ExecuteAsync(envelope, token);
            result.Success.ShouldBeTrue();
            var restricted = JsonSerializer.Deserialize<AssociationRoutingStatus>(result.PayloadBytes!, JsonSerializerOptions.Web)!;
            restricted.OperationId.ShouldBe(current.OperationId);
            restricted.CorrectionHistory.ShouldBeNull();
        }
        owner.Allows = request => request.Owner != "Projects" || request.ResourceId != current.CorrectedProjectId;
        (await query.ExecuteAsync(envelope, token)).Success.ShouldBeFalse();
    }

    /// <summary>Missing optional candidate detail cannot mask a verified completion.</summary>
    [Fact]
    public async Task CompletedCorrectionWithoutCandidateDetailRetainsCompletionAction()
    {
        var token = TestContext.Current.CancellationToken;
        var stream = Timeline(false);
        var plan = Published(stream[2]).ImpactManifest!;
        var store = new ReadModelAssociationProjectionStore(new AtomicOperationStatusReadModelStore());
        var handler = new AssociationProjectionHandler(store, new TrustedAuthorityClock());
        var sdk = new ChatBotDomainProjectionHandler(null!, null!, handler, null!, null!, null!, null!, null!);
        _ = sdk.Project(new(plan.TenantId, "chatbot", plan.AssociationId, stream[..^1]));
        var prior = (await store.GetAsync(plan.TenantId, plan.AssociationId, token)).ShouldNotBeNull();
        await store.SaveAsync(prior with { Candidates = [] }, token);
        _ = sdk.Project(new(plan.TenantId, "chatbot", plan.AssociationId, [stream[^1]]));
        var current = (await store.GetAsync(plan.TenantId, plan.AssociationId, token)).ShouldNotBeNull();
        var result = ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(current, plan.CorrelationId);
        result.Candidates.ShouldBeEmpty();
        result.LifecycleState.ShouldBe(LifecycleState.Corrected);
        result.NextActionReasonCodes.ShouldBe([Hexalith.ChatBot.Contracts.Messages.ChatBotMessageCodes.AssociationCorrectionPropagationComplete]);
    }

    /// <summary>A missing or foreign inventory cannot downgrade a bound event to historical correction handling.</summary>
    [Fact]
    public static void CorrectionRequiresTheExactCommittedManifest()
    {
        var stream = AssociationAggregateTests.CorrectionWithProgressAndNote("start");
        var correction = Published(stream[2]);
        var manifest = correction.ImpactManifest.ShouldNotBeNull();
        var decision = correction.DecisionAudit.ShouldNotBeNull();
        foreach (var invalid in new[]
        {
            correction with { ImpactManifest = null },
            correction with { ResponsibleOwnerRole = "foreign" },
            correction with { DecisionAudit = decision with { ImpactManifestDigest = null } },
            correction with { ImpactManifest = manifest with { TenantId = "foreign" } },
            correction with { ImpactManifest = manifest with { Items = manifest.Items.Skip(1).ToArray() } },
            correction with { ImpactManifest = manifest with { OperationId = manifest.CorrelationId } },
            correction with { ImpactManifest = manifest with { CorrectedProjectId = "project-003" } },
        })
        {
            AssociationProjectionTranslator.TryCreateNotification(invalid).ShouldBeNull();
        }

        var valid = AssociationProjectionTranslator.TryCreateNotification(correction).ShouldNotBeNull();
        valid.PropagationProgressDenominator.ShouldBe(manifest.Items.Count);
        valid.RequiredStoreKeys.ShouldBe(manifest.StoreKeys);
        valid.PropagationEstimatedCompletionAtUtc.ShouldBe(manifest.EstimatedCompletionAtUtc);
        valid.OperationId.ShouldBe(manifest.OperationId);
        valid.CorrelationId.ShouldBe(manifest.CorrelationId);
        var operations = AssociationProjectionTranslator.TryCreateNotification(
            correction with { ResponsibleOwnerRole = Coordinator.ResponsibleOwnerRole }).ShouldNotBeNull();
        operations.ResponsibleOwnerRole.ShouldBe(Coordinator.ResponsibleOwnerRole);
        operations.SafeNextAction.ShouldBe(Coordinator.PendingNextSafeAction);
    }

    /// <summary>Verifies failed attempts, an intervening note, a delay and late dispositions across SDK and byte-store replay.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RoutingExposesOnlyAuthorizedProgressAndBothProjectsRemainBlockedUntilCompletion(bool vector)
    {
        var token = TestContext.Current.CancellationToken;
        var stream = Timeline(vector);
        var plan = Published(stream[2]).ImpactManifest.ShouldNotBeNull();
        var bytes = new AtomicOperationStatusReadModelStore();
        var store = new ReadModelAssociationProjectionStore(bytes);
        var projects = new ReadModelProjectConversationProjectionStore(bytes);
        var readiness = new ProjectionCorrectedContextReadinessPolicy(store);
        var clock = new TrustedAuthorityClock();
        var handler = new AssociationProjectionHandler(store, clock, projects);
        var sdk = new ChatBotDomainProjectionHandler(null!, null!, handler, null!, null!, null!, null!, null!);
        var source = new MailboxAssociationProjectionTestSource([]);
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var query = new AssociationRoutingStatusQueryHandler(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            TrustedAuthorityFixture.Authorizer(clock, owner), store, mailboxSource: new(source), clock: clock);
        var envelope = new Hexalith.EventStore.Contracts.Queries.QueryEnvelope(plan.TenantId, "chatbot", plan.AssociationId,
            query.QueryType, JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(plan.AssociationId, null)),
            "01ARZ3NDEKTSV4RRFFQ69G5FAE", "actor-alpha");

        async Task<AssociationRoutingStatus> ReadAsync(int count)
        {
            source.SetAssociationEvent(plan.AssociationId, stream[0], stream[1..count]);
            var result = await query.ExecuteAsync(envelope, token).ConfigureAwait(true);
            result.Success.ShouldBeTrue();
            string json = System.Text.Encoding.UTF8.GetString(result.PayloadBytes!);
            foreach (string forbidden in new[] { "owner-ChatBot", "folder-record-0", "sent-mail-0", "auditDigest",
                "actorDigests", "resourceId", "failureReasonCode", "private-retry-code", plan.InventoryDigest })
            {
                json.ShouldNotContain(forbidden);
            }
            var status = JsonSerializer.Deserialize<AssociationRoutingStatus>(json, JsonSerializerOptions.Web).ShouldNotBeNull();
            status.OperationId.ShouldBe(plan.OperationId);
            status.CorrelationId.ShouldBe(plan.CorrelationId);
            status.SupersedingCorrectionId.ShouldBe(plan.CorrectionId);
            status.PredecessorAssociationId.ShouldBe(plan.AssociationId);
            status.PropagationEstimatedCompletionAtUtc.ShouldBe(plan.EstimatedCompletionAtUtc);
            status.SourceVersion.ShouldBe(count);
            status.PropagationProgressDenominator.ShouldBe(plan.Items.Count);
            var progress = status.CorrectionProgress.ShouldNotBeNull();
            progress.SourceVersion.ShouldBe(plan.SourceVersion);
            progress.Items.Select(item => item.ItemId).ShouldBe(plan.Items.Select(item => item.ItemId));
            progress.Items.Count(item => item.Kind == "folder-record").ShouldBe(2);
            progress.Items.Any(item => item.Kind == "vector-reindex").ShouldBe(vector);
            return status;
        }

        void Project(ProjectionEventDto[] events) => _ = sdk.Project(new(plan.TenantId, "chatbot", plan.AssociationId, events));

        Project(stream[..3]);
        var frozen = await ReadAsync(3);
        frozen.PropagationProgressNumerator.ShouldBe(0);
        frozen.ResponsibleOwnerRole.ShouldBe(Coordinator.ResponsibleOwnerRole);
        frozen.SafeNextAction.ShouldBe(Coordinator.PendingNextSafeAction);
        frozen.CorrectionProgress!.Items.ShouldAllBe(item => item.State == "outstanding" && item.Attempts.Count == 0);
        await VerifyProjectsAsync(false);
        foreach (var project in new[] { plan.PriorProjectId, plan.CorrectedProjectId })
        {
            owner.Allows = request => request.Owner != "Projects" || request.ResourceId != project;
            (await query.ExecuteAsync(envelope, token)).Success.ShouldBeFalse();
        }
        owner.Allows = _ => true;
        Project(stream[3..7]);
        var delayed = await ReadAsync(7);
        delayed.LifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
        delayed.PropagationProgressNumerator.ShouldBe(0);
        delayed.FailedStoreKeys.ShouldNotBeNull().ShouldBe([plan.StoreKeys[0]]);
        delayed.ResponsibleOwnerRole.ShouldBe(Coordinator.ResponsibleOwnerRole);
        delayed.SafeNextAction.ShouldBe(Coordinator.DelayedNextSafeAction);
        var incident = delayed.CorrectionProgress!.Incidents.ShouldHaveSingleItem();
        incident.Severity.ShouldBe("P2");
        incident.IncidentId.ShouldBe(plan.IncidentId);
        incident.Revision.ShouldBe(7);
        delayed.CorrectionProgress.Items[0].State.ShouldBe("failed");
        await VerifyProjectsAsync(false);

        Project(stream[7..^1]);
        var awaitingCompletion = await ReadAsync(stream.Length - 1);
        awaitingCompletion.LifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
        awaitingCompletion.PropagationProgressNumerator.ShouldBe(plan.Items.Count);
        awaitingCompletion.FailedStoreKeys.ShouldNotBeNull().ShouldBeEmpty();
        awaitingCompletion.CorrectionProgress!.CompletedAtUtc.ShouldBeNull();
        await VerifyProjectsAsync(false);
        Project([stream[^1]]);
        var complete = await ReadAsync(stream.Length);
        complete.LifecycleState.ShouldBe(LifecycleState.Corrected);
        complete.IsCorrectedContextStale.ShouldBeFalse();
        complete.NextActionReasonCodes.ShouldBe([Hexalith.ChatBot.Contracts.Messages.ChatBotMessageCodes.AssociationCorrectionPropagationComplete]);
        complete.SafeNextAction.ShouldBeNull();
        complete.ResponsibleOwnerRole.ShouldBeNull();
        complete.CorrectionProgress!.CompletedAtUtc.ShouldNotBeNull();
        complete.CorrectionProgress.Incidents.ShouldHaveSingleItem().ShouldBe(incident);
        complete.CorrectionProgress.Items[0].Attempts.Select(attempt => attempt.Outcome).ShouldBe(["failed", "success"]);
        complete.CorrectionProgress.Items.Select(item => item.State).ShouldContain("contained");
        complete.CorrectionProgress.Items.Select(item => item.State).ShouldContain("compensation-required");
        complete.CorrectionProgress.Items.Select(item => item.State).ShouldContain("cannot-repair");
        complete.CorrectionProgress.Items.Single(item => item.Kind == "conversation-record").Attempts
            .ShouldHaveSingleItem().NewSourceVersion.ShouldBe(18);
        await VerifyProjectsAsync(true);
        var stored = bytes.StoredJson(AssociationCandidateView.KeyFor(plan.TenantId, plan.AssociationId));
        stored.ShouldNotContain("folder-record-0");
        stored.ShouldNotContain("owner-ChatBot");
        (await store.GetAsync("tenant-other", plan.AssociationId, token)).ShouldBeNull();

        Project(stream);
        JsonSerializer.Serialize(await ReadAsync(stream.Length)).ShouldBe(JsonSerializer.Serialize(complete));
        await VerifyProjectsAsync(true);

        async Task VerifyProjectsAsync(bool completed)
        {
            (await readiness.EvaluateAssociationContextAsync(plan.TenantId, plan.AssociationId, token).ConfigureAwait(true)).IsUsable.ShouldBe(completed);
            (await readiness.EvaluateProjectAsync("tenant-other", plan.PriorProjectId, token).ConfigureAwait(true)).IsUsable.ShouldBeTrue();
            (await readiness.EvaluateProjectAsync(plan.TenantId, "project-003", token).ConfigureAwait(true)).IsUsable.ShouldBeTrue();
            foreach (string project in new[] { plan.PriorProjectId, plan.CorrectedProjectId })
            {
                var ready = await readiness.EvaluateProjectAsync(plan.TenantId, project, token).ConfigureAwait(true);
                ready.IsUsable.ShouldBe(completed);
                var page = await projects.ReadPageAsync(plan.TenantId, project, null, 50, token).ConfigureAwait(true);
                page.Items.ShouldNotBeEmpty();
                var ai = await new DefaultProjectAiContextPackageAssembler().AssembleAsync(
                    new(plan.TenantId, project, await projects.ReadAiContextPackageItemsAsync(plan.TenantId, project, token).ConfigureAwait(true),
                        plan.CorrelationId, !ready.IsUsable), token).ConfigureAwait(true);
                var result = ChatBotReadQueryResultMapper.BuildProjectConversationResponse(
                    project, plan.TenantId, page, null, plan.CorrelationId, ai, !ready.IsUsable);
                if (!completed)
                {
                    result.Status.ShouldBe(ProjectConversationReadStatus.Blocked);
                    result.Items.ShouldAllBe(item => item.IsCorrectedContextStale == true);
                }
                if (!completed || project == plan.PriorProjectId)
                {
                    ai.IncludedFiles.ShouldBeEmpty();
                    ai.SourceEvidenceReferences.ShouldBeEmpty();
                }
                else
                {
                    ai.SourceEvidenceReferences.ShouldNotBeEmpty();
                }
            }
        }
    }

    /// <summary>A forged transition, gap, stale delivery or missing audit cannot release the correction block.</summary>
    [Fact]
    public async Task SparseAndFlattenedDeliveriesCannotBypassFrozenMembership()
    {
        var token = TestContext.Current.CancellationToken;
        var stream = Timeline(false);
        var plan = Published(stream[2]).ImpactManifest.ShouldNotBeNull();
        var store = new InMemoryAssociationProjectionStore();
        var handler = new AssociationProjectionHandler(store, new TrustedAuthorityClock());
        var sdk = new ChatBotDomainProjectionHandler(null!, null!, handler, null!, null!, null!, null!, null!);
        _ = sdk.Project(new(plan.TenantId, "chatbot", plan.AssociationId, stream[..3]));
        var start = Published(stream[3]);
        var failure = Published(stream[5]);
        var delay = Published(stream[6]);
        var success = Published(stream[7]);
        var proof = success.ImpactProof.ShouldNotBeNull();
        var complete = Published(stream[^1]);
        var empty = handler.CreateReplay();
        await Should.ThrowAsync<InvalidOperationException>(() => empty.TranslateAsync(complete with
        {
            DerivationKernelVersion = "flattened", ThresholdPolicyVersion = "flattened",
        }, true, token));
        (await handler.TranslateAsync(start with { RequiredStoreKeys = [plan.StoreKeys[0]] }, true, token)).ShouldBeNull();
        await Should.ThrowAsync<InvalidOperationException>(() => handler.TranslateAsync(complete, true, token));
        _ = sdk.Project(new(plan.TenantId, "chatbot", plan.AssociationId, stream[3..6]));
        foreach (var invalid in new[]
        {
            delay with { DelayAuditDigest = null }, delay with { DelayedAtUtc = plan.EstimatedCompletionAtUtc },
            delay with { IncidentId = "foreign" }, delay with { Severity = "P3" },
            delay with { SafeNextAction = "private@example.test" },
            success with { SequenceNumber = 7, ImpactProof = proof with { ExpectedRevision = 6 } },
        })
        {
            (await handler.TranslateAsync(invalid, true, token)).ShouldBeNull();
        }

        _ = sdk.Project(new(plan.TenantId, "chatbot", plan.AssociationId, [stream[6]]));
        foreach (var invalid in new[]
        {
            success with { ImpactProof = null }, success with { StoreKey = plan.StoreKeys[1] },
            success with { CorrelationId = plan.AssociationId }, success with { PayloadSourceVersion = 2 },
            success with { ImpactProof = proof with { ActorId = CorrectionImpactManifest.Coordinator } },
            success with { ImpactProof = proof with { ExpectedRevision = 6 } },
            success with { ImpactProof = proof with { NewSourceVersion = proof.OldSourceVersion } },
            success with { ImpactProof = proof with { AuditDigest = "" } },
            success with { ImpactProof = proof with { AuditDigest = AssociationRoutingAudit.Digest("unrelated") } },
            success with { ImpactProof = proof with { EvidenceDigest = AssociationRoutingAudit.Digest("unrelated") } },
            success with { ImpactProof = proof with { AuditDigest = failure.ImpactProof!.AuditDigest } },
            success with { ImpactProof = TestCorrectionImpactInventory.Record(plan, plan.Items[0], success.SequenceNumber - 1,
                proof.ActorId, new(plan.AssociationId, plan.CorrectionId, plan.WorkflowInstanceId, plan.StoreKeys[0], plan.SourceVersion,
                    plan.PriorProjectId, plan.CorrectedProjectId, success.PropagationStartedAtUtc!.Value, success.PropagationCompletedAtUtc!.Value,
                    "success", null, "metadata_only", "collaboration_input", Coordinator.SchemaVersion), failure.ImpactProof!.EvidenceDigest) },
            success with { ImpactProof = proof with { EvidenceDigest = "" } },
            success with { StoreOutcome = "contained" },
            success with { PropagationStartedAtUtc = plan.StartedAtUtc },
            complete with { SequenceNumber = 8 },
            complete with { SequenceNumber = 8, DerivationKernelVersion = "flattened", ThresholdPolicyVersion = "flattened" },
        })
        {
            (await handler.TranslateAsync(invalid, true, token)).ShouldBeNull();
        }
        var accepted = (await handler.TranslateAsync(success, true, token)).ShouldNotBeNull();
        await handler.HandleAsync(accepted, token);
        (await handler.TranslateAsync(success with { StoreOutcome = "failed" }, true, token)).ShouldBeNull();
        (await handler.TranslateAsync(failure, true, token)).ShouldBeNull();
        (await handler.TranslateAsync(success with
        {
            SequenceNumber = 9, ImpactProof = proof with { ExpectedRevision = 8, AuditDigest = new string('b', 64) },
        }, true, token)).ShouldBeNull();
        await handler.HandleAsync((await handler.TranslateAsync(success, true, token)).ShouldNotBeNull(), token);
        var persisted = (await store.GetAsync(plan.TenantId, plan.AssociationId, token)).ShouldNotBeNull();
        persisted.CorrectionProgress!.Progress.Items[0].Attempts.Count.ShouldBe(2);
        persisted.LifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
        persisted.PropagationProgressNumerator.ShouldBe(1);
        persisted.IsCorrectedContextStale.ShouldBeTrue();
    }

    /// <summary>A startup outage can breach the deadline before the workflow binds its inventory.</summary>
    [Fact]
    public async Task StartingLateKeepsTheIncidentAndEscalation()
    {
        var token = TestContext.Current.CancellationToken;
        var stream = Timeline(false);
        var plan = Published(stream[2]).ImpactManifest.ShouldNotBeNull();
        var store = new InMemoryAssociationProjectionStore();
        var handler = new AssociationProjectionHandler(store, new TrustedAuthorityClock());
        var sdk = new ChatBotDomainProjectionHandler(null!, null!, handler, null!, null!, null!, null!, null!);
        _ = sdk.Project(new(plan.TenantId, "chatbot", plan.AssociationId,
            [.. stream[..3], stream[6] with { SequenceNumber = 4 }, stream[3] with { SequenceNumber = 5 }]));
        var view = (await store.GetAsync(plan.TenantId, plan.AssociationId, token)).ShouldNotBeNull();
        view.SourceVersion.ShouldBe(5);
        view.LifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
        view.SafeNextAction.ShouldBe(Coordinator.DelayedNextSafeAction);
        view.CorrectionProgress.ShouldNotBeNull().Progress.Incidents.ShouldHaveSingleItem().Revision.ShouldBe(4);
        view.CompletedStoreKeys.ShouldNotBeNull().ShouldBeEmpty();
    }

    private static ProjectionEventDto[] Timeline(bool vector)
    {
        var seed = AssociationAggregateTests.CorrectionWithProgressAndNote("start");
        var correction = JsonSerializer.Deserialize<MailboxEmailAssociationCorrected>(seed[2].Payload, JsonSerializerOptions.Web)!;
        var original = correction.ImpactManifest!;
        var plan = TestCorrectionImpactInventory.Manifest(original.TenantId, original.AssociationId, original.IntakeId,
            original.CorrectionId, original.PriorProjectId, original.CorrectedProjectId, original.OperationId,
            original.CorrelationId, original.SourceVersion, original.StartedAtUtc, vector);
        var start = JsonSerializer.Deserialize<MailboxAssociationCorrectionPropagationStarted>(seed[3].Payload, JsonSerializerOptions.Web)!;
        var history = new List<ProjectionEventDto> { seed[0], seed[1] };
        Append(correction with { ImpactManifest = plan, DecisionAudit = correction.DecisionAudit! with { ImpactManifestDigest = plan.InventoryDigest } });
        Append(start with
        {
            RequiredStoreKeys = plan.StoreKeys, EstimatedCompletionAtUtc = plan.EstimatedCompletionAtUtc,
            NextSafeAction = Coordinator.PendingNextSafeAction, SchemaVersion = Coordinator.SchemaVersion,
        });
        history.Add(seed[4]);
        var time = plan.StartedAtUtc.AddSeconds(5);
        Record(plan.Items[0], "failed");
        time = plan.EstimatedCompletionAtUtc.AddMinutes(1);
        Append(new MailboxAssociationCorrectionPropagationDelayed(plan.AssociationId, plan.IntakeId, plan.TenantId,
            start.SourceMailboxId, start.SourceConversationId, start.SourceThreadId, plan.CorrectionId, plan.WorkflowInstanceId,
            plan.SourceVersion, plan.PriorProjectId, plan.CorrectedProjectId, time, Coordinator.ResponsibleOwnerRole,
            Coordinator.DelayedNextSafeAction, "deadline", start.RedactionState, start.RetentionClass, Coordinator.SchemaVersion,
            plan.CorrelationId)
        {
            IncidentId = plan.IncidentId,
            Severity = "P2",
            AuditDigest = CorrectionImpactProof.DelayAuditDigest(
                plan.TenantId, plan.AssociationId, plan.CorrectionId, plan.IncidentId, "deadline", plan.CorrelationId, time),
        });
        foreach (var item in plan.Items)
        {
            time = time.AddSeconds(2);
            Record(item, item.RequiredOutcome != "disposition" ? "success" : item.Kind switch
            {
                "external-effect" => "compensation-required", "sent-mail" => "cannot-repair", _ => "contained",
            });
        }
        Append(new MailboxAssociationCorrectionPropagationCompleted(plan.AssociationId, plan.IntakeId, plan.TenantId,
            start.SourceMailboxId, start.SourceConversationId, start.SourceThreadId, plan.CorrectionId, plan.WorkflowInstanceId,
            plan.SourceVersion, plan.PriorProjectId, plan.CorrectedProjectId, plan.StoreKeys, time,
            CorrectionPropagationStatuses.Complete, start.RedactionState, start.RetentionClass, Coordinator.SchemaVersion, plan.CorrelationId));
        return [.. history];

        void Record(CorrectionImpactItem item, string outcome)
        {
            var proof = TestCorrectionImpactInventory.Record(plan, item, history.Count, item.ActorId, new(
                plan.AssociationId, plan.CorrectionId, plan.WorkflowInstanceId, item.StoreKey, plan.SourceVersion,
                plan.PriorProjectId, plan.CorrectedProjectId, time.AddSeconds(-1), time, outcome,
                outcome == "failed" ? "private-retry-code" : null, start.RedactionState, start.RetentionClass, Coordinator.SchemaVersion));
            Append(new MailboxAssociationCorrectionStoreInvalidated(plan.AssociationId, plan.IntakeId, plan.TenantId,
                start.SourceMailboxId, start.SourceConversationId, start.SourceThreadId, plan.CorrectionId, item.StoreKey,
                plan.WorkflowInstanceId, plan.SourceVersion, plan.PriorProjectId, plan.CorrectedProjectId, time.AddSeconds(-1),
                time, outcome, outcome == "failed" ? "private-retry-code" : null, start.RedactionState, start.RetentionClass,
                Coordinator.SchemaVersion, plan.CorrelationId) { ImpactProof = proof });
        }

        void Append<T>(T payload) => history.Add(new(typeof(T).FullName!, JsonSerializer.SerializeToUtf8Bytes(payload, JsonSerializerOptions.Web),
            "json", history.Count + 1, plan.StartedAtUtc, plan.CorrelationId, $"event-{history.Count + 1}"));
    }

    private static PublishedAssociationEvent Published(ProjectionEventDto item)
    {
        var body = JsonSerializer.Deserialize<PublishedAssociationEvent>(item.Payload, JsonSerializerOptions.Web).ShouldNotBeNull();
        return body with
        {
            AggregateId = body.PayloadAssociationId, EventTypeName = item.EventTypeName, Domain = "chatbot",
            SequenceNumber = item.SequenceNumber, Timestamp = item.Timestamp,
        };
    }

    /// <summary>Projection rejects a P2 delayed event whose DelayAuditDigest does not match the canonical P2 audit envelope.</summary>
    [Fact]
    public async Task ProjectionRejectsForgedDelayAuditDigest()
    {
        var token = TestContext.Current.CancellationToken;
        var harness = new CorrectionPropagationHarness { PoisonUntilDelayed = "association-routing" };
        _ = await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, harness);
        var events = harness.History;
        var delayedIdx = Array.FindIndex(events, e => e.EventTypeName == AssociationProjectionTranslator.CorrectionPropagationDelayedEventType);
        delayedIdx.ShouldBeGreaterThan(0);

        var original = JsonSerializer.Deserialize<MailboxAssociationCorrectionPropagationDelayed>(events[delayedIdx].Payload, JsonSerializerOptions.Web)!;
        var forged = original with { AuditDigest = new string('d', 64) };
        var tamperedEvents = events.ToArray();
        tamperedEvents[delayedIdx] = events[delayedIdx] with { Payload = JsonSerializer.SerializeToUtf8Bytes(forged, JsonSerializerOptions.Web) };

        var associations = new InMemoryAssociationProjectionStore();
        var handler = new AssociationProjectionHandler(associations, harness);
        var sdk = new ChatBotDomainProjectionHandler(null!, null!, handler, null!, null!, null!, null!, null!);
        _ = sdk.Project(new(harness.Request.TenantId, "chatbot", harness.Request.AssociationId, tamperedEvents[..(delayedIdx + 1)]));

        var view = await associations.GetAsync(harness.Request.TenantId, harness.Request.AssociationId, token);
        view.ShouldNotBeNull();
        view.CorrectionProgress.ShouldNotBeNull().Progress.Incidents.ShouldBeEmpty();
        view.LifecycleState.ShouldBe(LifecycleState.Correcting);
    }

    /// <summary>Authority lapse inside BuildAuthorizedStatusAsync must propagate as AuthorizationDenied and skip CorrectionTargetsAsync.</summary>
    [Fact]
    public async Task AuthorityLapseDuringHistoryLookupPropagatesAsAuthorizationDenied()
    {
        var token = TestContext.Current.CancellationToken;
        var harness = new CorrectionPropagationHarness(legacyProject: "project-legacy");
        (await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, harness)).Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        var first = harness.Manifest;
        var events = harness.History;
        var associations = new InMemoryAssociationProjectionStore();
        var handler = new AssociationProjectionHandler(associations, harness);
        var sdk = new ChatBotDomainProjectionHandler(null!, null!, handler, null!, null!, null!, null!, null!);
        _ = sdk.Project(new(first.TenantId, "chatbot", first.AssociationId, events));

        var source = new MailboxAssociationProjectionTestSource([]);
        source.SetAssociationEvent(first.AssociationId, events[0], events[1..]);
        var clock = new TrustedAuthorityClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var attemptSink = new RecordingAttemptSink();
        var attempts = new Hexalith.ChatBot.Server.Audit.ChatBotAttemptRecorder(clock, attemptSink);
        var directory = new CountingProjectDirectory();

        // Advance clock past authority TTL on the stream read inside BuildAuthorizedStatusAsync (after initial scope/view checks).
        var lapsingReader = new LapsingAssociationSourceReader(source, () => clock.UtcNow = clock.UtcNow.AddMinutes(30));
        var query = new AssociationRoutingStatusQueryHandler(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            TrustedAuthorityFixture.Authorizer(clock, owner),
            associations,
            mailboxSource: new MailboxAssociationSourceReader(lapsingReader),
            directory: directory,
            attempts: attempts,
            clock: clock);
        var envelope = new Hexalith.EventStore.Contracts.Queries.QueryEnvelope(
            first.TenantId, "chatbot", first.AssociationId,
            query.QueryType,
            JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(first.AssociationId, null)),
            first.CorrelationId, "actor-alpha");

        var result = await query.ExecuteAsync(envelope, token);
        result.Success.ShouldBeFalse();
        directory.ListCalls.ShouldBe(0);
        attemptSink.Reasons.ShouldContain("authorization_denied");
    }

    private sealed class RecordingAttemptSink : Hexalith.ChatBot.Server.Audit.IChatBotAttemptSink
    {
        public List<string> Reasons { get; } = [];
        public ValueTask<bool> RecordAsync(Hexalith.ChatBot.Server.Audit.ChatBotAttemptRecord attempt, CancellationToken cancellationToken)
        {
            Reasons.Add(attempt.ReasonCode);
            return ValueTask.FromResult(true);
        }
    }

    private sealed class CountingProjectDirectory : Hexalith.ChatBot.Server.Adapters.Projects.IProjectDirectory
    {
        public int ListCalls { get; private set; }
        public ValueTask<Hexalith.ChatBot.Server.Adapters.Projects.ProjectDirectoryAssociationResult> FindAuthorizedCandidatesAsync(
            Hexalith.ChatBot.Server.Adapters.Projects.ProjectDirectoryAssociationRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(new Hexalith.ChatBot.Server.Adapters.Projects.ProjectDirectoryAssociationResult(true, [], []));
        public ValueTask<IReadOnlyList<string>> ListCorrectionTargetsAsync(string tenantId, string correlationId, CancellationToken cancellationToken = default)
        {
            ListCalls++;
            return ValueTask.FromResult<IReadOnlyList<string>>([]);
        }
    }

    private sealed class LapsingAssociationSourceReader(MailboxAssociationProjectionTestSource inner, Action onSecondRead)
        : Hexalith.EventStore.Client.Streams.IAuthoritativeEventStreamReader
    {
        private int _reads;
        public async Task<Hexalith.EventStore.Contracts.Streams.AuthoritativeStreamReadResult> ReadAsync(
            Hexalith.EventStore.Contracts.Identity.AggregateIdentity identity, CancellationToken cancellationToken = default)
        {
            var result = await inner.ReadAsync(identity, cancellationToken).ConfigureAwait(false);
            if (++_reads == 2)
            {
                onSecondRead();
            }
            return result;
        }
    }
}
