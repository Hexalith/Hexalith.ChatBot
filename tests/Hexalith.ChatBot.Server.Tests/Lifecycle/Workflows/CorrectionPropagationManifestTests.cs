using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Tests.Audit;
using Hexalith.ChatBot.Server.Tests.Association;
using Hexalith.ChatBot.Server.Tests.Gateway;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Projections.DerivedStores;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Identity;

using Microsoft.AspNetCore.DataProtection;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Lifecycle.Workflows;

/// <summary>Exercises the workflow's authority and delivery boundaries.</summary>
public sealed class CorrectionPropagationManifestTests
{
    /// <summary>Late M2 recovery still requires matching derivatives in every partition.</summary>
    [Fact]
    public async Task DelayedVectorOwnerCanVerifyTheRebuildAndComplete()
    {
        var harness = new CorrectionPropagationHarness(includesVector: true) { PoisonUntilDelayed = "vector-reindex" };
        var result = await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, harness);
        var state = await harness.Request.ReadCurrentAsync(harness);
        var item = harness.Manifest.Items.Single(member => member.Kind == "vector-reindex");
        harness.Alerts.Alerts.ShouldHaveSingleItem();
        state.CorrectionIncident!.Severity.ShouldBe("P2");
        foreach (var cls in DerivedStorePartition.AllClasses)
        {
            var entry = await harness.DerivedStore.GetAsync(cls, harness.Manifest.TenantId, item.ResourceId, TestContext.Current.CancellationToken);
            entry!.ContentDigest.ShouldBe($"reindex:{harness.Manifest.CorrectionId}:2");
        }
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Corrected);
        state.CorrectionPropagationStores[item.StoreKey].ImpactProof!.ActorId.ShouldBe(item.ActorId);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
    }

    /// <summary>A timeout crossing the deadline must yield to the P2 before any failure append.</summary>
    [Fact]
    public async Task TimeoutAcrossDeadlineDefersFailureUntilIncident()
    {
        var harness = new CorrectionPropagationHarness { TimeoutAcrossDeadline = true };
        var request = harness.Request;
        await harness.CallStartAsync(new(request, harness.Manifest.StoreKeys));
        var input = new CorrectionPropagationStoreActivityInput(request, harness.Manifest.StoreKeys[0], harness.UtcNow);
        (await harness.CallStoreAsync(input)).FailureReasonCode.ShouldBe(CorrectionPropagationWorkflowFailureCodes.SloExceeded);
        (await request.ReadCurrentAsync(harness)).CorrectionAttempts.ShouldBeEmpty();
        (await CorrectionPropagationWorkflowRunner.RunAsync(request, harness)).Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        harness.Alerts.Alerts.ShouldHaveSingleItem();
        (await request.ReadCurrentAsync(harness)).CorrectionIncident!.Severity.ShouldBe("P2");
    }

    /// <summary>A delivery received after the deadline cannot rely on its earlier owner finish time.</summary>
    [Fact]
    public async Task FirstLateOwnerDeliveryRequiresIncidentEvenIfFinishedOnTime()
    {
        var harness = new CorrectionPropagationHarness { LateOwnerDelivery = true };
        await harness.CallStartAsync(new(harness.Request, harness.Manifest.StoreKeys));
        var input = new CorrectionPropagationStoreActivityInput(harness.Request, harness.Manifest.StoreKeys[0], harness.UtcNow);
        var result = await harness.CallStoreAsync(input);
        result.Confirmed.ShouldBeFalse();
        (await harness.Request.ReadCurrentAsync(harness)).CorrectionAttempts.ShouldBeEmpty();
        var resumed = await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, harness);
        resumed.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        harness.Alerts.Alerts.ShouldHaveSingleItem();
    }

    /// <summary>Each positive receipt must be backed by the recorded owner decision.</summary>
    [Fact]
    public async Task CommittedOwnerHasParticipatingAuditEvidence()
    {
        var harness = new CorrectionPropagationHarness();
        await harness.CallStartAsync(new(harness.Request, harness.Manifest.StoreKeys));
        await harness.CallStoreAsync(new(harness.Request, harness.Manifest.StoreKeys[0], harness.UtcNow));
        var ack = (await harness.Request.ReadCurrentAsync(harness)).CorrectionAttempts.ShouldHaveSingleItem();
        var recorded = harness.Audit.Envelopes.Single(entry => entry.ActorId == ack.ImpactProof!.ActorId);
        AssociationRoutingAudit.Digest(recorded).ShouldBe(ack.ImpactProof!.AuditDigest);
        recorded.Outcome.ShouldBe(ack.Outcome);
        recorded.SourceEvidenceRefs.ShouldContain($"item:{ack.ImpactProof.ItemId}");
        recorded.SourceEvidenceRefs.ShouldContain($"operation:{harness.Request.OperationId}");
    }

    /// <summary>A successful dispatch alone cannot authorize an unaudited owner result.</summary>
    [Fact]
    public async Task MissingOwnerAuditPreventsAcknowledgement()
    {
        var harness = new CorrectionPropagationHarness { OwnerAudit = new WormAuditTestData.UnavailableAuditWriter() };
        await harness.CallStartAsync(new(harness.Request, harness.Manifest.StoreKeys));
        var result = await harness.CallStoreAsync(new(harness.Request, harness.Manifest.StoreKeys[0], harness.UtcNow));
        result.Confirmed.ShouldBeFalse();
        var state = await harness.Request.ReadCurrentAsync(harness);
        state.CorrectionPropagationCompletedStoreCount.ShouldBe(0);
        state.CorrectionAttempts.ShouldHaveSingleItem().Outcome.ShouldBe("failed");
    }

    /// <summary>A transient audit failure retries the same P2, and exhaustion never emits an alert.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    public async Task DelayAuditRetriesAreBoundedAndDoNotInventIncidents(int outages)
    {
        var harness = new CorrectionPropagationHarness { DelayAuditOutages = outages };
        harness.UtcNow = harness.Manifest.EstimatedCompletionAtUtc.AddSeconds(1);
        var result = await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, harness);
        var state = await harness.Request.ReadCurrentAsync(harness, requireStart: false);
        harness.Delays.Count.ShouldBe(outages == 1 ? 2 : 5);
        harness.Delays.Distinct().ShouldHaveSingleItem();
        if (outages == 1)
        {
            state.AssociationLifecycleState.ShouldBe(LifecycleState.Corrected);
            harness.Alerts.Alerts.ShouldHaveSingleItem();
            harness.Audit.Envelopes.Count(entry => entry.IdempotencyKey == state.CorrectionIncident!.IncidentId).ShouldBe(1);
            return;
        }
        harness.Alerts.Alerts.ShouldBeEmpty();
        state.CorrectionIncident.ShouldBeNull();
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Failed);
        var status = await harness.Status.TryGetAsync(harness.Request.TenantId, harness.Request.OperationId, TestContext.Current.CancellationToken);
        status!.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Failed);
        status.WorkflowLastFailureCode.ShouldBe(CorrectionPropagationWorkflowFailureCodes.AuditUnavailable);
    }

    /// <summary>A placeholder cannot prove that a store has been rebuilt.</summary>
    [Fact]
    public async Task MetadataOnlyActivityCannotReportSuccess()
    {
        TrustedAuthorityClock clock = new();
        MetadataOnlyCorrectionPropagationStoreActivity activity = new(CorrectionPropagationStoreKeys.EvidenceSnapshot, clock);
        var result = await activity.InvalidateAndRebuildAsync(new("tenant-alpha", "association-alpha", "intake-alpha",
            "correction-alpha", "workflow", activity.StoreKey, 3, "project-old", "project-new", "case-alpha",
            clock.UtcNow, "correlation-alpha"), TestContext.Current.CancellationToken);

        result.IsSuccessful.ShouldBeFalse();
        result.FailureReasonCode.ShouldBe(CorrectionPropagationWorkflowFailureCodes.StoreUnavailable);
    }

    /// <summary>Message IDs must be grammar-valid and bound to the tenant, correction and command.</summary>
    [Fact]
    public async Task WorkflowMessagesAreDeterministicAndTenantScoped()
    {
        DurableRecoveryEventStoreClient sdk = new();
        EventStoreCorrectionPropagationCommandWriter writer = new(sdk,
            new DataProtectionChatBotAdmissionMarker(new EphemeralDataProtectionProvider()));
        var request = new CorrectionPropagationHarness().Request;
        foreach (var delivery in new[] { request, request, new CorrectionPropagationHarness(tenant: "tenant-beta").Request })
        {
            StartMailboxAssociationCorrectionPropagation start = new(delivery.AssociationId, delivery.IntakeId, delivery.CorrectionId,
                delivery.WorkflowInstanceId, delivery.PriorProjectId, delivery.CorrectedProjectId, delivery.RequireManifest().StoreKeys,
                delivery.SourceVersion, delivery.StartedAtUtc, delivery.EstimatedCompletionAtUtc, "operations", "wait-for-propagation",
                DaprCorrectionPropagationCoordinator.SchemaVersion);
            await writer.SubmitAsync(delivery, nameof(StartMailboxAssociationCorrectionPropagation), start, TestContext.Current.CancellationToken);
        }

        string id = sdk.SubmittedRequests[0].MessageId;
        MessageIdGrammar.IsValid(id, version: 1).ShouldBeTrue();
        sdk.SubmittedRequests[0].IdempotencyKey.ShouldBe(id);
        sdk.SubmittedRequests[1].MessageId.ShouldBe(id);
        sdk.SubmittedRequests[2].MessageId.ShouldNotBe(id);
    }

    /// <summary>Only the mapped worker can submit a repair independently of the workflow.</summary>
    [Fact]
    public async Task OwnerSubmissionRequiresItsOriginalRevisionAndAuthenticatedActor()
    {
        CorrectionPropagationHarness harness = new();
        var request = harness.Request;
        var manifest = harness.Manifest;
        var item = manifest.Items.First();
        await harness.CallStartAsync(new(request, manifest.StoreKeys));
        var state = await request.ReadCurrentAsync(harness);
        var owner = new ControlledCorrectionOwner(harness, item.Kind, item.ActorId);
        CorrectionPropagationActivityRequest input = new(request.TenantId, request.AssociationId, request.IntakeId,
            request.CorrectionId, request.WorkflowInstanceId, item.StoreKey, request.SourceVersion,
            request.PriorProjectId, request.CorrectedProjectId, string.Empty, request.StartedAtUtc, request.CorrelationId,
            ImpactItem: item, OperationId: request.OperationId, ExpectedRevision: state.LastAppliedSourceVersion,
            AttemptId: AssociationRoutingAudit.Digest(item.ItemId));
        (await owner.InvalidateAndRebuildAsync(input, TestContext.Current.CancellationToken)).IsSuccessful.ShouldBeTrue();
        var receipt = (await request.ReadCurrentAsync(harness)).CorrectionAttempts.ShouldHaveSingleItem();
        receipt.ImpactProof!.ActorId.ShouldBe(item.ActorId);
        receipt.ImpactProof.ExpectedRevision.ShouldBe(state.LastAppliedSourceVersion);
        (await harness.CallStoreAsync(new(request, item.StoreKey, request.StartedAtUtc))).Confirmed.ShouldBeTrue();
        harness.Calls.ShouldHaveSingleItem();
    }

    /// <summary>The EventStore writer refuses new unbound writes, owner impersonation and standalone completion.</summary>
    [Fact]
    public async Task WorkflowCannotSignOwnerSuccessOrLegacyWrites()
    {
        DurableRecoveryEventStoreClient sdk = new();
        EventStoreCorrectionPropagationCommandWriter writer = new(sdk,
            new DataProtectionChatBotAdmissionMarker(new EphemeralDataProtectionProvider()));
        var request = new CorrectionPropagationHarness().Request;
        var manifest = request.RequireManifest();
        var item = manifest.Items.First();
        var token = TestContext.Current.CancellationToken;
        AcknowledgeMailboxAssociationCorrectionStoreInvalidated ack = new(
            request.AssociationId, request.CorrectionId, request.WorkflowInstanceId, item.StoreKey,
            request.SourceVersion, request.PriorProjectId, request.CorrectedProjectId, request.StartedAtUtc,
            request.StartedAtUtc, "success", null, "metadata_only", "collaboration_input", DaprCorrectionPropagationCoordinator.SchemaVersion);
        ack = ack with { ImpactProof = TestCorrectionImpactInventory.Record(manifest, item, 3, item.ActorId, ack) };
        await Should.ThrowAsync<InvalidOperationException>(writer.SubmitAsync(request,
            nameof(AcknowledgeMailboxAssociationCorrectionStoreInvalidated), ack, token).AsTask());
        await Should.ThrowAsync<InvalidOperationException>(writer.SubmitAsync(request,
            nameof(CompleteMailboxAssociationCorrectionPropagation), new CompleteMailboxAssociationCorrectionPropagation(
                request.AssociationId, request.CorrectionId, request.WorkflowInstanceId, request.SourceVersion,
                request.StartedAtUtc, CorrectionPropagationStatuses.Complete, DaprCorrectionPropagationCoordinator.SchemaVersion), token).AsTask());
        await Should.ThrowAsync<InvalidOperationException>(writer.SubmitAsync(request with { ImpactManifest = null },
            nameof(StartMailboxAssociationCorrectionPropagation), new StartMailboxAssociationCorrectionPropagation(
                request.AssociationId, request.IntakeId, request.CorrectionId, request.WorkflowInstanceId, request.PriorProjectId,
                request.CorrectedProjectId, manifest.StoreKeys, request.SourceVersion, request.StartedAtUtc, request.EstimatedCompletionAtUtc,
                "operations", "wait-for-propagation", DaprCorrectionPropagationCoordinator.SchemaVersion), token).AsTask());
        sdk.SubmittedRequests.ShouldBeEmpty();
    }

    /// <summary>All inventory entries, including distinct records of one kind and explicit dispositions, are required.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyCommittedOwnersCanCompleteTheFrozenManifest(bool vector)
    {
        CorrectionPropagationHarness harness = new(vector) { PendingOnce = "folder-index" };
        var manifest = harness.Manifest;
        var result = await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, harness);

        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        var state = await harness.Request.ReadCurrentAsync(harness);
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Corrected);
        state.CorrectionAttempts.Count.ShouldBe(manifest.Items.Count);
        state.CorrectionPropagationCompletedStoreCount.ShouldBe(manifest.Items.Count);
        harness.Calls.Where(call => call.ImpactItem!.Kind == "folder-index")
            .Select(call => call.RemoteOperationId).ShouldBe([null, "operation-one"]);
        harness.Calls.Where(call => call.ImpactItem!.Kind == "folder-record").Count().ShouldBe(2);
        harness.Calls.Where(call => call.ImpactItem!.Kind == "vector-reindex")
            .Select(call => call.CorrectedCaseId).ShouldBe(vector ? ["resolved-case"] : Array.Empty<string>());
        harness.Alerts.Alerts.ShouldBeEmpty();
        foreach (var item in manifest.Items)
        {
            var ack = state.CorrectionPropagationStores[item.StoreKey];
            var record = harness.Records[(manifest.TenantId, item.ResourceId)];
            ack.ImpactProof!.ActorId.ShouldBe(item.ActorId);
            ack.ImpactProof.OldSourceVersion.ShouldBe(item.SourceVersion);
            ack.ImpactProof.NewSourceVersion.ShouldBe(record.Version);
            ack.ImpactProof.OperationId.ShouldBe(manifest.OperationId);
            if (item.RequiredOutcome == "disposition")
            {
                ack.Outcome.ShouldBe("contained");
                record.Project.ShouldBe(manifest.PriorProjectId);
            }
            else
            {
                record.Project.ShouldBe(manifest.CorrectedProjectId);
            }
        }

        int calls = harness.Calls.Count;
        var replay = await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, harness);
        replay.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        harness.Calls.Count.ShouldBe(calls);
        (await harness.Request.ReadCurrentAsync(harness)).LastAppliedSourceVersion.ShouldBe(state.LastAppliedSourceVersion);
    }

    /// <summary>The real vector activity rebuilds the exact resource and the owner separately confirms every tenant partition.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VectorOwnerConfirmsOnlyTheExpectedRebuiltVersion(bool superseded)
    {
        CorrectionPropagationHarness harness = new(includesVector: true);
        var request = harness.Request;
        var item = harness.Manifest.Items.Single(member => member.Kind == CorrectionPropagationStoreKeys.VectorReindex);
        const string otherTenant = "tenant-beta";
        var token = TestContext.Current.CancellationToken;
        foreach (var partition in DerivedStorePartition.AllClasses)
        {
            await harness.DerivedStore.PutAsync(partition, request.TenantId, item.ResourceId,
                DerivedStoreEntry.Create(item.ResourceId, "prior"), token);
            await harness.DerivedStore.PutAsync(partition, otherTenant, item.ResourceId,
                DerivedStoreEntry.Create(item.ResourceId, "foreign"), token);
        }

        if (superseded)
        {
            var newer = await harness.Reindexer.ReindexVectorsAsync(request.TenantId, "newer", request.SourceVersion + 1,
                [item.ResourceId], request.StartedAtUtc, token);
            newer.EntriesRebuilt.ShouldBe(DerivedStorePartition.AllClasses.Count);
        }

        var result = await CorrectionPropagationWorkflowRunner.RunAsync(request, harness);
        var current = await request.ReadCurrentAsync(harness);
        var ack = current.CorrectionPropagationStores[item.StoreKey];
        result.Status.ShouldBe(superseded ? CorrectionPropagationWorkflowStatuses.Delayed : CorrectionPropagationWorkflowStatuses.Completed);
        ack.IsSuccessful.ShouldBe(!superseded);
        ack.ImpactProof!.ActorId.ShouldBe(superseded ? CorrectionImpactManifest.Coordinator : item.ActorId);
        if (!superseded)
        {
            current.CorrectionAttempts.Count(entry => entry.StoreKey == item.StoreKey).ShouldBe(1);
            (await harness.CallStoreAsync(new(request, item.StoreKey, request.StartedAtUtc))).Confirmed.ShouldBeTrue();
            (await request.ReadCurrentAsync(harness)).LastAppliedSourceVersion.ShouldBe(current.LastAppliedSourceVersion);
        }

        var stale = await harness.Reindexer.ReindexVectorsAsync(request.TenantId, "older", request.SourceVersion - 1,
            [item.ResourceId], request.StartedAtUtc, token);
        stale.VersionGuardSkipped.ShouldBeTrue();
        foreach (var partition in DerivedStorePartition.AllClasses)
        {
            var entry = await harness.DerivedStore.GetAsync(partition, request.TenantId, item.ResourceId, token);
            entry!.ContentDigest.ShouldBe(superseded ? "reindex:newer:3" : $"reindex:{request.CorrectionId}:2");
            (await harness.DerivedStore.GetAsync(partition, otherTenant, item.ResourceId, token))!.ContentDigest.ShouldBe("foreign");
        }
    }

    /// <summary>Exhaustion wakes at the correct deadline, then retrying an isolated item can finish the original correction.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PoisonOwnerRecoveringAfterTheDeadlineRetainsOneAuditedP2(bool vector)
    {
        CorrectionPropagationHarness harness = new(vector) { PoisonUntilDelayed = "association-routing" };
        var result = await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, harness);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        var state = await harness.Request.ReadCurrentAsync(harness);
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Corrected);
        state.CorrectionAttempts.Count(entry => entry.Outcome == "failed").ShouldBe(5);
        var incident = state.CorrectionIncident.ShouldNotBeNull();
        incident.Severity.ShouldBe("P2");
        incident.DelayedAtUtc.ShouldBe(harness.Manifest.EstimatedCompletionAtUtc.AddMilliseconds(1));
        var envelope = harness.Audit.Envelopes.Single(entry => entry.IdempotencyKey == incident.IncidentId);
        AssociationRoutingAudit.Digest(envelope).ShouldBe(incident.AuditDigest);
        harness.Alerts.Alerts.ShouldHaveSingleItem().FirstBreakLocator.ShouldBe($"correction-propagation-p2:{incident.IncidentId}");
        state.CorrectionAttempts.Last().StoreKey.ShouldBe("association-routing");
        state.CorrectionAttempts.Last().Outcome.ShouldBe("success");
        (await harness.CallDelayAsync(new(harness.Request, incident.ReasonCode, incident.DelayedAtUtc)))
            .ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        harness.Alerts.Alerts.ShouldHaveSingleItem();
        harness.Audit.Envelopes.Count(entry => entry.IdempotencyKey == incident.IncidentId).ShouldBe(1);
    }

    /// <summary>A false success, missing dependency and missing case cannot mask valid work by other owners.</summary>
    [Fact]
    public async Task MissingAndUnconfirmedOwnersRemainOutstandingAfterRetries()
    {
        CorrectionPropagationHarness harness = new(true, missing: "candidate-ranking")
        {
            FalseSuccess = "file-disclosure",
            NoCase = true,
        };
        var result = await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, harness);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        var state = await harness.Request.ReadCurrentAsync(harness);
        state.AssociationLifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
        state.CorrectionPropagationCompletedAtUtc.ShouldBeNull();
        harness.Progress!.StoresCompleted.ShouldBe(harness.Manifest.Items.Count - 3);
        state.CorrectionAttempts.Where(entry => entry.Outcome == "failed").ShouldAllBe(entry =>
            entry.ImpactProof!.ActorId == CorrectionImpactManifest.Coordinator);
        state.CorrectionAttempts.Where(entry => entry.Outcome != "failed").ShouldAllBe(entry =>
            entry.ImpactProof!.ActorId != CorrectionImpactManifest.Coordinator);
        foreach (var kind in new[] { "candidate-ranking", "file-disclosure", "vector-reindex" })
        {
            var item = harness.Manifest.Items.Single(member => member.Kind == kind);
            state.CorrectionPropagationStores[item.StoreKey].IsSuccessful.ShouldBeFalse();
        }
        await Should.ThrowAsync<InvalidOperationException>(harness.CallCompleteAsync(harness.Request));
    }

    /// <summary>Neither replay nor an unapproved activity may overwrite a later resource or append another result.</summary>
    [Fact]
    public async Task VersionConflictsAndTamperedInputsCannotChangeOtherPartitions()
    {
        CorrectionPropagationHarness harness = new();
        var request = harness.Request;
        var item = harness.Manifest.Items.First();
        await harness.CallStartAsync(new(request, harness.Manifest.StoreKeys));
        harness.Records[(request.TenantId, item.ResourceId)] = (17, "project-later");
        harness.Records[("tenant-beta", item.ResourceId)] = (1, "project-other");
        CorrectionPropagationStoreActivityInput input = new(request, item.StoreKey, harness.UtcNow);
        (await harness.CallStoreAsync(input)).Confirmed.ShouldBeFalse();
        (await harness.CallStoreAsync(input)).Confirmed.ShouldBeFalse();
        await Should.ThrowAsync<InvalidOperationException>(harness.CallStoreAsync(input with { StoreKey = "unknown" }));
        foreach (var invalid in new[]
        {
            request with { TenantId = "tenant-beta" },
            request with { OperationId = "other" },
            request with { SourceVersion = 1 },
            request with { ImpactManifest = harness.Manifest with { Items = [item] } },
        })
        {
            await Should.ThrowAsync<InvalidOperationException>(harness.CallStoreAsync(input with { Request = invalid }));
        }
        harness.Calls.ShouldHaveSingleItem();
        harness.Records[(request.TenantId, item.ResourceId)].ShouldBe((17L, "project-later"));
        harness.Records[("tenant-beta", item.ResourceId)].ShouldBe((1L, "project-other"));
        (await request.ReadCurrentAsync(harness)).CorrectionAttempts.ShouldHaveSingleItem().Outcome.ShouldBe("failed");
    }

    /// <summary>A paused worker must recheck the last attempt and deadline before contacting the owner.</summary>
    [Fact]
    public async Task ResumedActivitiesRespectNewerAttemptsAndRequireAnIncidentBeforeLateWork()
    {
        CorrectionPropagationHarness harness = new() { FalseSuccess = "association-routing" };
        var request = harness.Request;
        await harness.CallStartAsync(new(request, harness.Manifest.StoreKeys));
        CorrectionPropagationStoreActivityInput input = new(request, "association-routing", harness.UtcNow);
        harness.UtcNow = harness.UtcNow.AddSeconds(5);
        var newer = input with { StartedAtUtc = harness.UtcNow, Attempt = 2 };
        (await harness.CallStoreAsync(newer)).Confirmed.ShouldBeFalse();
        (await harness.CallStoreAsync(input)).Confirmed.ShouldBeFalse();
        harness.UtcNow = request.EstimatedCompletionAtUtc.AddSeconds(1);
        var late = input with { StartedAtUtc = harness.UtcNow, Attempt = 3 };
        (await harness.CallStoreAsync(late)).FailureReasonCode.ShouldBe(CorrectionPropagationWorkflowFailureCodes.SloExceeded);
        harness.Calls.ShouldHaveSingleItem();
        (await request.ReadCurrentAsync(harness)).CorrectionAttempts.ShouldHaveSingleItem();
    }

    /// <summary>A successfully submitted but absent start must not authorize any owner and cannot suppress the P2.</summary>
    [Fact]
    public async Task LostStartDeliveryStillRaisesADurableIncident()
    {
        CorrectionPropagationHarness harness = new() { DropStart = true };
        var result = await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, harness);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        harness.Calls.ShouldBeEmpty();
        var state = await harness.Request.ReadCurrentAsync(harness, requireStart: false);
        state.CorrectionPropagationStartedAtUtc.ShouldBeNull();
        state.CorrectionIncident.ShouldNotBeNull();
        harness.Alerts.Alerts.ShouldHaveSingleItem();
    }

    /// <summary>The inclusive deadline and a lost delay commit cannot create a false P2 alert.</summary>
    [Fact]
    public async Task P2RequiresBothTheAuditAndACommittedIncidentAfterDeadline()
    {
        CorrectionPropagationHarness harness = new() { DropDelay = true };
        var deadline = harness.Manifest.EstimatedCompletionAtUtc;
        harness.UtcNow = deadline;
        var delay = new CorrectionPropagationDelayInput(harness.Request, CorrectionPropagationWorkflowFailureCodes.SloExceeded);
        await Should.ThrowAsync<InvalidOperationException>(harness.CallDelayAsync(delay));
        harness.Audit.Envelopes.ShouldBeEmpty();
        harness.UtcNow = deadline.AddSeconds(1);
        await Should.ThrowAsync<InvalidOperationException>(harness.CallDelayAsync(delay));
        harness.Audit.Envelopes.ShouldHaveSingleItem();
        harness.Alerts.Alerts.ShouldBeEmpty();
        (await harness.Request.ReadCurrentAsync(harness, requireStart: false)).CorrectionIncident.ShouldBeNull();
    }

    /// <summary>Failed precommit writes prevent both a store dispatch and a P2 alert.</summary>
    [Fact]
    public async Task UnavailableAuditCannotAuthorizeSideEffects()
    {
        CorrectionPropagationHarness harness = new();
        var audit = new WormAuditTestData.UnavailableAuditWriter();
        await harness.CallStartAsync(new(harness.Request, harness.Manifest.StoreKeys));
        var activity = new CorrectionPropagationRunStoreActivity(harness.Catalog, harness, audit: audit);
        var result = await activity.RunAsync(null!, new(harness.Request, harness.Manifest.StoreKeys[0], harness.UtcNow));
        result.FailureReasonCode.ShouldBe(CorrectionPropagationWorkflowFailureCodes.AuditUnavailable);
        harness.Calls.ShouldBeEmpty();
        harness.UtcNow = harness.Manifest.EstimatedCompletionAtUtc.AddSeconds(1);
        var delay = new CorrectionPropagationDelayActivity(harness, harness.Alerts, audit, harness);
        (await delay.RunAsync(null!, new(harness.Request, CorrectionPropagationWorkflowFailureCodes.SloExceeded)))
            .ShouldBe(CorrectionPropagationWorkflowFailureCodes.AuditUnavailable);
        harness.Alerts.Alerts.ShouldBeEmpty();
        (await harness.Request.ReadCurrentAsync(harness)).CorrectionIncident.ShouldBeNull();
    }

    /// <summary>An async pending poll survives another owner advancing the stream revision and transient poll errors past round 5.</summary>
    [Fact]
    public async Task PendingAsyncOwnerSurvivesConcurrentStreamCommitAndTransientPollFailurePastRoundFive()
    {
        CorrectionPropagationHarness harness = new();
        var request = harness.Request;
        string asyncKey = harness.Manifest.StoreKeys[0];
        string otherKey = harness.Manifest.StoreKeys[1];
        await harness.CallStartAsync(new(request, harness.Manifest.StoreKeys));

        // 1. Concurrent stream commit during a healthy awaiting-completion poll must NOT turn it into Unconfirmed.
        var asyncItem = harness.Manifest.Items.Single(i => i.StoreKey == asyncKey);
        var concurrentOwner = new ConcurrentPendingOwner(asyncItem.Kind, asyncItem.ActorId, asyncKey, async () =>
        {
            var otherItem = harness.Manifest.Items.Single(i => i.StoreKey == otherKey);
            var current = await request.ReadCurrentAsync(harness).ConfigureAwait(false);
            var ack = new AcknowledgeMailboxAssociationCorrectionStoreInvalidated(
                request.AssociationId, request.CorrectionId, request.WorkflowInstanceId, otherKey, request.SourceVersion,
                request.PriorProjectId, request.CorrectedProjectId, harness.UtcNow, harness.UtcNow, "success", null,
                "metadata_only", "collaboration_input", DaprCorrectionPropagationCoordinator.SchemaVersion);
            (await harness.CommitOwnerAsync(ack, otherItem.ActorId, current.LastAppliedSourceVersion, request.SourceVersion,
                AssociationRoutingAudit.Digest("other-owner"), TestContext.Current.CancellationToken).ConfigureAwait(false)).ShouldBeTrue();
        });
        var singleCatalog = new CorrectionPropagationActivityCatalog([concurrentOwner]);
        var activity = new CorrectionPropagationRunStoreActivity(singleCatalog, harness, audit: harness.Audit, clock: harness);
        var pollResult = await activity.RunAsync(null!, new(request, asyncKey, harness.UtcNow, Attempt: 1));
        pollResult.IsPending.ShouldBeTrue();
        pollResult.RemoteOperationId.ShouldBe("remote-op-001");

        // 2. Transient poll failure on round 5 must preserve RemoteOperationId and keep polling before deadline.
        int asyncCalls = 0;
        List<string?> observedRemoteIds = [];
        var steps = new ScriptedManifestSteps(request, harness.UtcNow)
        {
            OnStore = input =>
            {
                if (input.StoreKey != asyncKey)
                {
                    return Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "success", null, input.StartedAtUtc, Confirmed: true));
                }

                asyncCalls++;
                observedRemoteIds.Add(input.RemoteOperationId);
                return asyncCalls switch
                {
                    <= 4 => Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "awaiting-completion", null, input.StartedAtUtc, "remote-op-001")),
                    5 => Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.Unconfirmed, input.StartedAtUtc)),
                    6 => Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "awaiting-completion", null, input.StartedAtUtc, "remote-op-001")),
                    _ => Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "success", null, input.StartedAtUtc, Confirmed: true)),
                };
            },
        };

        var result = await CorrectionPropagationWorkflowRunner.RunAsync(request, steps);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        steps.DelayCalls.ShouldBe(0);
        observedRemoteIds.Skip(1).ShouldAllBe(static id => id == "remote-op-001");
        steps.CurrentUtc.ShouldBeLessThanOrEqualTo(request.EstimatedCompletionAtUtc);
    }

    /// <summary>Activity-reported SloExceeded halts the store loop and enters P2 delay immediately without a 30-second sleep.</summary>
    [Fact]
    public async Task ActivityObservedSloExceededBreaksStoreLoopAndRecordsDelayImmediately()
    {
        CorrectionPropagationHarness harness = new();
        var request = harness.Request;
        var steps = new ScriptedManifestSteps(request, harness.UtcNow);
        int storeCallsBeforeDelay = 0;
        steps.OnStore = input =>
        {
            if (steps.DelayCalls == 0)
            {
                storeCallsBeforeDelay++;
                // Advance only the shared clock (ReadUtcAsync), simulating workflow ObservedUtc() lagging behind.
                steps.ExternalClock = request.EstimatedCompletionAtUtc.AddSeconds(1);
                return Task.FromResult(new CorrectionPropagationActivityResult(
                    input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.SloExceeded, input.StartedAtUtc));
            }

            return Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "success", null, input.StartedAtUtc, Confirmed: true));
        };

        var result = await CorrectionPropagationWorkflowRunner.RunAsync(request, steps);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        storeCallsBeforeDelay.ShouldBe(1);
        steps.DelayCalls.ShouldBe(1);
        steps.Timers.ShouldBeEmpty();
    }

    /// <summary>Transient CallStartAsync outages must not consume the 5-attempt store retry budget.</summary>
    [Fact]
    public async Task StartupFailuresDoNotStarveStoreRetryBudget()
    {
        CorrectionPropagationHarness harness = new();
        var request = harness.Request;
        var steps = new ScriptedManifestSteps(request, harness.UtcNow)
        {
            FailStartCount = 4,
        };
        int firstStoreCalls = 0;
        steps.OnStore = input =>
        {
            if (input.StoreKey == harness.Manifest.StoreKeys[0] && ++firstStoreCalls <= 3)
            {
                return Task.FromResult(new CorrectionPropagationActivityResult(
                    input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.StoreUnavailable, input.StartedAtUtc));
            }

            return Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "success", null, input.StartedAtUtc, Confirmed: true));
        };

        var result = await CorrectionPropagationWorkflowRunner.RunAsync(request, steps);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        steps.DelayCalls.ShouldBe(0);
        firstStoreCalls.ShouldBe(4);
    }

    /// <summary>Once a transient failure recovers and only healthy async work remains, retry status must clear the stale failure code.</summary>
    [Fact]
    public async Task ClearedTransientFailurePublishesPendingNotStaleOutageDuringAsyncPoll()
    {
        CorrectionPropagationHarness harness = new();
        var request = harness.Request;
        string transientKey = harness.Manifest.StoreKeys[0];
        string asyncKey = harness.Manifest.StoreKeys[1];
        int transientCalls = 0;
        int asyncCalls = 0;
        var steps = new ScriptedManifestSteps(request, harness.UtcNow)
        {
            OnStore = input =>
            {
                if (input.StoreKey == transientKey)
                {
                    return ++transientCalls == 1
                        ? Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.StoreUnavailable, input.StartedAtUtc))
                        : Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "success", null, input.StartedAtUtc, Confirmed: true));
                }

                if (input.StoreKey == asyncKey)
                {
                    return ++asyncCalls <= 2
                        ? Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "awaiting-completion", null, input.StartedAtUtc, "remote-op-002"))
                        : Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "success", null, input.StartedAtUtc, Confirmed: true));
                }

                return Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "success", null, input.StartedAtUtc, Confirmed: true));
            },
        };

        var result = await CorrectionPropagationWorkflowRunner.RunAsync(request, steps);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        var retryingStatuses = steps.RetryStatuses
            .Where(static s => s.WorkflowStatus == CorrectionPropagationWorkflowStatuses.Retrying)
            .ToArray();
        retryingStatuses.Length.ShouldBe(2);
        retryingStatuses[0].FailureCode.ShouldBe(CorrectionPropagationWorkflowFailureCodes.StoreUnavailable);
        retryingStatuses[1].FailureCode.ShouldBe(CorrectionPropagationWorkflowFailureCodes.None);
    }

    /// <summary>If all owners completed on time before the workflow wakes past deadline, RunManifestAsync must complete without Delayed/SloExceeded status.</summary>
    [Fact]
    public async Task OnTimeCompletionBeforeDelayWakeCompletesWithoutFalseDelayedStatus()
    {
        CorrectionPropagationHarness harness = new();
        var request = harness.Request;
        await harness.CallStartAsync(new(request, harness.Manifest.StoreKeys));
        foreach (string key in harness.Manifest.StoreKeys)
        {
            (await harness.CallStoreAsync(new(request, key, harness.UtcNow, Attempt: 1))).Confirmed.ShouldBeTrue();
        }

        // Advance past deadline before the workflow wakes up; aggregate is already Corrected with zero incidents.
        harness.UtcNow = request.EstimatedCompletionAtUtc.AddSeconds(5);
        var result = await CorrectionPropagationWorkflowRunner.RunAsync(request, harness);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        result.FailureReasonCode.ShouldBeNull();
        harness.Alerts.Alerts.ShouldBeEmpty();
        harness.StatusHistory.ShouldNotContain(static p => p.Status == CorrectionPropagationWorkflowStatuses.Delayed);
    }

    /// <summary>EventStoreCorrectionPropagationCommandWriter.ReadAsync reads authoritative state and activities poll across async commit lag.</summary>
    [Fact]
    public async Task EventStoreCommandWriterReadAsyncAndDelayedCommitPollingConfirmEventuallyVisibleEvents()
    {
        var token = TestContext.Current.CancellationToken;
        CorrectionPropagationHarness harness = new();
        var request = harness.Request;

        // Exercise EventStoreCorrectionPropagationCommandWriter.ReadAsync through IServiceScopeFactory.
        var streamReader = new Hexalith.ChatBot.Server.Tests.Projections.ReviewQueueTestStreamReader(identity =>
            identity.TenantId == request.TenantId && identity.AggregateId == request.AssociationId
                ? new(identity, harness.History.Length, harness.UtcNow,
                    [.. harness.History.Select(h => new Hexalith.EventStore.Contracts.Streams.StreamReadEvent(
                        h.SequenceNumber, h.EventTypeName, h.Payload, h.SerializationFormat, 1,
                        h.MessageId ?? $"event-{h.SequenceNumber}", h.CorrelationId, null, h.Timestamp, null))],
                    "fixture")
                : null);
        Microsoft.Extensions.DependencyInjection.IServiceCollection serviceCollection = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        serviceCollection.Add(Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton(
            new Hexalith.ChatBot.Server.Projections.MailboxAssociationSourceReader(streamReader)));
        using var services = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(serviceCollection);
        var marker = new DataProtectionChatBotAdmissionMarker(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        var writer = new EventStoreCorrectionPropagationCommandWriter(
            new AcceptingGatewayClient(),
            marker,
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>(services),
            commitPollAttempts: 4,
            commitPollDelay: TimeSpan.FromMilliseconds(1));
        var readState = await writer.ReadAsync(request, token);
        readState.ShouldNotBeNull();
        readState.CorrectionImpactManifest!.InventoryDigest.ShouldBe(harness.Manifest.InventoryDigest);

        // Exercise bounded commit-wait polling when Start commits become visible on poll 3.
        var laggingWriter = new LaggingCommandWriter(harness, invisibleReadsAfterSubmit: 2);
        var startActivity = new CorrectionPropagationStartActivity(laggingWriter);
        (await startActivity.RunAsync(null!, new(request, harness.Manifest.StoreKeys))).ShouldBeTrue();
        laggingWriter.ReadsSinceSubmit.ShouldBe(3);

        // Exercise bounded commit-wait polling for DelayActivity as well.
        harness.UtcNow = request.EstimatedCompletionAtUtc.AddSeconds(1);
        var delayActivity = new CorrectionPropagationDelayActivity(laggingWriter, harness.Alerts, harness.Audit, harness);
        (await delayActivity.RunAsync(null!, new(request, CorrectionPropagationWorkflowFailureCodes.SloExceeded)))
            .ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        laggingWriter.ReadsSinceSubmit.ShouldBe(3);
    }

    private sealed class ConcurrentPendingOwner(string kind, string actorId, string storeKey, Func<Task> onCall) : ICorrectionPropagationStoreActivity
    {
        public string StoreKey => kind;

        public string? ActorId => actorId;

        public async ValueTask<CorrectionPropagationActivityResult> InvalidateAndRebuildAsync(
            CorrectionPropagationActivityRequest request, CancellationToken cancellationToken)
        {
            await onCall().ConfigureAwait(false);
            return new(storeKey, "awaiting-completion", null, request.StartedAtUtc, "remote-op-001");
        }
    }

    private sealed class ScriptedManifestSteps(CorrectionPropagationRequest request, DateTimeOffset startUtc) : ICorrectionPropagationWorkflowSteps
    {
        private int _startCalls;
        public DateTimeOffset CurrentUtc { get; private set; } = startUtc;
        public DateTimeOffset ExternalClock { get; set; } = startUtc;
        public int FailStartCount { get; init; }
        public int DelayCalls { get; private set; }
        public List<TimeSpan> Timers { get; } = [];
        public List<CorrectionPropagationRetryStatusInput> RetryStatuses { get; } = [];
        public Func<CorrectionPropagationStoreActivityInput, Task<CorrectionPropagationActivityResult>> OnStore { get; set; }
            = input => Task.FromResult(new CorrectionPropagationActivityResult(input.StoreKey, "success", null, input.StartedAtUtc, Confirmed: true));

        public void SetStatus(CorrectionPropagationWorkflowProgress progress) { }
        public Task<IReadOnlyList<string>> CallScopeAsync(CorrectionPropagationRequest req) => Task.FromResult(request.RequireManifest().StoreKeys);
        public Task<string> CallResolveCorrectedCaseAsync(CorrectionPropagationRequest req) => Task.FromResult("case-1");
        public Task CallRetryStatusAsync(CorrectionPropagationRetryStatusInput input)
        {
            RetryStatuses.Add(input);
            return Task.CompletedTask;
        }
        public Task CallStartAsync(CorrectionPropagationStartInput input)
        {
            if (++_startCalls <= FailStartCount)
            {
                throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
            }
            return Task.CompletedTask;
        }
        public Task<CorrectionPropagationActivityResult> CallStoreAsync(CorrectionPropagationStoreActivityInput input) => OnStore(input);
        public Task<DateTimeOffset> ReadUtcAsync() => Task.FromResult(ExternalClock);
        public Task CreateTimerAsync(TimeSpan delay)
        {
            Timers.Add(delay);
            CurrentUtc += delay;
            ExternalClock = CurrentUtc > ExternalClock ? CurrentUtc : ExternalClock + delay;
            return Task.CompletedTask;
        }
        public Task CallCompleteAsync(CorrectionPropagationRequest req) => Task.CompletedTask;
        public Task<string> CallDelayAsync(CorrectionPropagationDelayInput input)
        {
            DelayCalls++;
            return Task.FromResult(CorrectionPropagationWorkflowStatuses.Delayed);
        }
    }

    private sealed class AcceptingGatewayClient : Hexalith.EventStore.Client.Gateway.IEventStoreGatewayClient
    {
        public Task<Hexalith.EventStore.Contracts.Commands.SubmitCommandResponse> SubmitCommandAsync(
            Hexalith.EventStore.Contracts.Commands.SubmitCommandRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new Hexalith.EventStore.Contracts.Commands.SubmitCommandResponse(request.CorrelationId!, MessageId: request.MessageId));
        public Task<Hexalith.EventStore.Client.Gateway.EventStoreQueryResult> SubmitQueryAsync(
            Hexalith.EventStore.Contracts.Queries.SubmitQueryRequest request, string? ifNoneMatch = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<Hexalith.EventStore.Client.Gateway.EventStoreQueryResult<T>> SubmitQueryAsync<T>(
            Hexalith.EventStore.Contracts.Queries.SubmitQueryRequest request, string? ifNoneMatch = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<Hexalith.EventStore.Contracts.Streams.StreamReadPage> ReadStreamAsync(
            Hexalith.EventStore.Contracts.Streams.StreamReadRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class LaggingCommandWriter(CorrectionPropagationHarness inner, int invisibleReadsAfterSubmit) : ICorrectionPropagationCommandWriter
    {
        private Hexalith.ChatBot.Server.Operations.GovernedOperationState? _preSubmitState;
        public int CommitPollAttempts => 5;
        public TimeSpan CommitPollDelay => TimeSpan.FromMilliseconds(1);
        public int ReadsSinceSubmit { get; private set; }

        public async ValueTask<Hexalith.ChatBot.Server.Operations.GovernedOperationState?> ReadAsync(CorrectionPropagationRequest request, CancellationToken cancellationToken)
        {
            if (_preSubmitState is not null)
            {
                ReadsSinceSubmit++;
                if (ReadsSinceSubmit <= invisibleReadsAfterSubmit)
                {
                    return _preSubmitState;
                }
            }
            return await inner.ReadAsync(request, cancellationToken).ConfigureAwait(false);
        }

        public async ValueTask SubmitAsync<TCommand>(CorrectionPropagationRequest request, string commandType, TCommand command, CancellationToken cancellationToken)
        {
            _preSubmitState = await inner.ReadAsync(request, cancellationToken).ConfigureAwait(false);
            ReadsSinceSubmit = 0;
            await inner.SubmitAsync(request, commandType, command, cancellationToken).ConfigureAwait(false);
        }
    }
}
