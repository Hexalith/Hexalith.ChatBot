using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Projections.DerivedStores;
using Hexalith.ChatBot.Server.Tests.Association;
using Hexalith.ChatBot.Server.Tests.Projections;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Streams;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Lifecycle.Workflows;

/// <summary>Exercises the actual activities and aggregate against a controlled authoritative stream.</summary>
internal sealed class CorrectionPropagationHarness : ICorrectionPropagationWorkflowSteps, ICorrectionPropagationCommandWriter,
    ISystemClock, IMemoriesCaseResolver
{
    private readonly List<StreamReadEvent> _history = [];

    /// <summary>Starts with an association and a committed, audited correction.</summary>
    internal CorrectionPropagationHarness(bool includesVector = false, string? missing = null, string tenant = "tenant-alpha",
        string? legacyProject = null)
    {
        const string association = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        const string intake = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
        const string correlation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        long version = legacyProject is null ? 2 : 2 + 3 + CorrectionPropagationStoreKeys.RequiredM0.Count;
        Manifest = TestCorrectionImpactInventory.Manifest(tenant, association, intake,
            DaprCorrectionPropagationCoordinator.CorrectionIdFor(association, version), "project-old", "project-new",
            operation, correlation, version, UtcNow, includesVector);
        Request = new(tenant, "reviewer", association, intake, Manifest.CorrectionId, Manifest.WorkflowInstanceId,
            Manifest.PriorProjectId, Manifest.CorrectedProjectId, version, correlation, UtcNow, Manifest.EstimatedCompletionAtUtc,
            OperationId: operation, OperationAcceptedAtUtc: UtcNow, OperationClass: "correction") { ImpactManifest = Manifest };

        Append(new MailboxEmailAssociatedToProject(association, intake, tenant, legacyProject ?? "project-old", null, "mailbox", "conversation",
            null, [], [], 0.91, AssociationThresholdBand.Auto, [], "policy", "kernel", UtcNow, "metadata_only",
            "collaboration_input", 1, "v1", correlation));
        string digest = AssociationRoutingAudit.Digest("decision");
        var correction = new MailboxEmailAssociationCorrected(association, intake, tenant, "reviewer", "human", "mailbox", "conversation",
            null, AssociationCorrectionKind.ProjectReassignment, "project-old", "project-new", null, association, association,
            ["project-old", "project-new"], [new("association:correction", digest, "association-correction",
                VisibilityState: "available", RedactionState: "metadata_only", FreshnessState: "fresh") { RetentionClass = "collaboration_input" }],
            [], 0.91, AssociationThresholdBand.Auto, [], "policy", "kernel", UtcNow, UtcNow, "source",
            "metadata_only", "collaboration_input", version, "v1", correlation, "ui", null, "metadata_only", "policy",
            CorrectionPropagationStatuses.Pending)
        {
            CorrectionId = Manifest.CorrectionId,
            ImpactManifest = Manifest,
            DecisionAudit = new(operation, "reviewer", "human", "ui", correlation, digest, AssociationDecisionSlot.ForRound(association, version - 1), version - 1, digest,
                digest, digest, digest, 1, digest, UtcNow, UtcNow.AddMinutes(1), "project-reassignment", "wait-for-propagation",
                null, null, null, null) { ImpactManifestDigest = Manifest.InventoryDigest },
        };
        if (legacyProject is not null) { AppendLegacyCorrection(legacyProject, correction); }
        Append(correction);
        Reindexer = new InMemoryVectorReindexer(DerivedStore, new InMemoryVectorReindexLedger(), this);
        Catalog = new(Manifest.Items.Where(item => item.Kind != missing).DistinctBy(item => item.Kind)
            .Select(item => new ControlledCorrectionOwner(this, item.Kind, item.ActorId)));
        foreach (var item in Manifest.Items)
        {
            Records.Add((tenant, item.ResourceId), (item.SourceVersion, "project-old"));
        }
    }

    /// <summary>Committed history for replay via the SDK projection and trusted read boundary.</summary>
    internal ProjectionEventDto[] History => [.. _history.Select(item => new ProjectionEventDto(
        item.EventTypeName, item.Payload, item.SerializationFormat, item.SequenceNumber, item.Timestamp,
        item.CorrelationId ?? string.Empty, item.MessageId))];

    /// <summary>Frozen inventory.</summary>
    internal CorrectionImpactManifest Manifest { get; }

    /// <summary>Immutable workflow input.</summary>
    internal CorrectionPropagationRequest Request { get; }

    /// <summary>Only explicitly registered test owners.</summary>
    internal CorrectionPropagationActivityCatalog Catalog { get; }

    /// <summary>Committed pre-dispatch and delay evidence.</summary>
    internal InMemoryAuditWriter Audit { get; } = new();

    /// <summary>Actual operator alert sink.</summary>
    internal InMemoryOperatorAlertSink Alerts { get; } = new();

    /// <summary>Physical, tenant-partitioned derived store for the controlled vector owner.</summary>
    internal IDerivedStore DerivedStore { get; } = new InMemoryDerivedStore();

    /// <summary>Version-guarded reindex work, independent of receipt authority.</summary>
    internal IVectorReindexer Reindexer { get; }

    /// <summary>Controlled owner records, partitioned by tenant and resource.</summary>
    internal Dictionary<(string Tenant, string Resource), (long Version, string Project)> Records { get; } = [];

    /// <summary>Invocations reaching an owner.</summary>
    internal List<CorrectionPropagationActivityRequest> Calls { get; } = [];

    /// <summary>Inputs which bypass the aggregate to model an unconfirmed SDK submission.</summary>
    internal bool DropStart { get; set; }

    /// <summary>Simulates an accepted delay submission that never commits.</summary>
    internal bool DropDelay { get; init; }

    /// <summary>Simulates an unavailable case authority.</summary>
    internal bool NoCase { get; init; }

    /// <summary>Owner returning an unverified claim.</summary>
    internal string? FalseSuccess { get; set; }

    /// <summary>Owner recovering after the incident.</summary>
    internal string? PoisonUntilDelayed { get; init; }

    /// <summary>Asynchronous owner requiring a status poll.</summary>
    internal string? PendingOnce { get; init; }

    /// <summary>Simulates a timeout immediately after dispatch.</summary>
    internal bool TimeoutAcrossDeadline { get; set; }

    /// <summary>Simulates receipt delivery after the owner has finished.</summary>
    internal bool LateOwnerDelivery { get; init; }

    /// <summary>Separate owner audit availability.</summary>
    internal IAuditWriter? OwnerAudit { get; init; }

    /// <summary>Number of P2 audit attempts that fail before recovery.</summary>
    internal int DelayAuditOutages { get; init; }

    /// <summary>Observed incident inputs including retries.</summary>
    internal List<CorrectionPropagationDelayInput> Delays { get; } = [];

    /// <summary>Store written by actual status activities.</summary>
    internal Hexalith.ChatBot.Server.Gateway.Status.InMemoryOperationStatusStore Status { get; } = new();

    /// <summary>Last published durable workflow status.</summary>
    internal CorrectionPropagationWorkflowProgress? Progress { get; private set; }

    /// <summary>Observed workflow statuses in publication order.</summary>
    internal List<CorrectionPropagationWorkflowProgress> StatusHistory { get; } = [];

    /// <summary>Observed retry-status sink inputs in publication order.</summary>
    internal List<CorrectionPropagationRetryStatusInput> RetryStatuses { get; } = [];

    /// <summary>Observed timer delays in scheduling order.</summary>
    internal List<TimeSpan> Timers { get; } = [];

    /// <inheritdoc />
    public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    /// <inheritdoc />
    public DateTimeOffset CurrentUtc => UtcNow;

    /// <inheritdoc />
    public void SetStatus(CorrectionPropagationWorkflowProgress progress)
    {
        Progress = progress;
        StatusHistory.Add(progress);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> CallScopeAsync(CorrectionPropagationRequest request)
        => throw new InvalidOperationException("The legacy catalog cannot choose membership.");

    /// <inheritdoc />
    public Task<string> CallResolveCorrectedCaseAsync(CorrectionPropagationRequest request)
        => throw new InvalidOperationException("Unrelated items cannot depend on case resolution.");

    /// <inheritdoc />
    public Task CallRetryStatusAsync(CorrectionPropagationRetryStatusInput input)
    {
        RetryStatuses.Add(input);
        return new CorrectionPropagationRetryStatusActivity(new Hexalith.ChatBot.Server.Gateway.Status.OperationStatusWorkflowStatusSink(Status, this))
            .RunAsync(null!, input);
    }

    /// <inheritdoc />
    public Task CallStartAsync(CorrectionPropagationStartInput input)
        => new CorrectionPropagationStartActivity(this).RunAsync(null!, input);

    /// <inheritdoc />
    public Task<CorrectionPropagationActivityResult> CallStoreAsync(CorrectionPropagationStoreActivityInput input)
        => new CorrectionPropagationRunStoreActivity(Catalog, this, audit: Audit, caseResolver: this, clock: this)
            .RunAsync(null!, input);

    /// <inheritdoc />
    public Task CreateTimerAsync(TimeSpan delay)
    {
        delay.ShouldBeGreaterThan(TimeSpan.Zero);
        Timers.Add(delay);
        UtcNow += delay;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task CallCompleteAsync(CorrectionPropagationRequest request)
        => new CorrectionPropagationCompleteActivity(this, this).RunAsync(null!, request);

    /// <inheritdoc />
    public Task<string> CallDelayAsync(CorrectionPropagationDelayInput input)
    {
        Delays.Add(input);
        IAuditWriter writer = Delays.Count <= DelayAuditOutages ? new Hexalith.ChatBot.Server.Tests.Audit.WormAuditTestData.UnavailableAuditWriter() : Audit;
        return new CorrectionPropagationDelayActivity(this, Alerts, writer, this,
            statusSink: new Hexalith.ChatBot.Server.Gateway.Status.OperationStatusWorkflowStatusSink(Status, this)).RunAsync(null!, input);
    }

    /// <inheritdoc />
    public async ValueTask<GovernedOperationState?> ReadAsync(CorrectionPropagationRequest request, CancellationToken cancellationToken)
    {
        var reader = new MailboxAssociationSourceReader(new ReviewQueueTestStreamReader(identity =>
            identity.TenantId == Manifest.TenantId && identity.AggregateId == Manifest.AssociationId
                ? new(identity, _history.Count, UtcNow, _history, "fixture") : null));
        return await reader.ReadDecisionStateAsync(request.TenantId, request.AssociationId, null, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask SubmitAsync<TCommand>(CorrectionPropagationRequest request, string commandType,
        TCommand command, CancellationToken cancellationToken)
    {
        if (DropStart && command is StartMailboxAssociationCorrectionPropagation) { return; }
        if (command is DelayMailboxAssociationCorrectionPropagation delay)
        {
            Audit.Envelopes.ShouldContain(envelope => AssociationRoutingAudit.Digest(envelope) == delay.AuditDigest);
            Alerts.Alerts.ShouldBeEmpty();
            if (DropDelay) { return; }
        }
        if (command is AcknowledgeMailboxAssociationCorrectionStoreInvalidated failed)
        {
            failed.Outcome.ShouldBe("failed");
            Audit.Envelopes.ShouldContain(envelope => AssociationRoutingAudit.Digest(envelope) == failed.ImpactProof!.AuditDigest);
        }
        var state = await ReadAsync(request, cancellationToken).ConfigureAwait(false);
        var envelope = Envelope(commandType, CorrectionImpactManifest.Coordinator);
        DomainResult result = command switch
        {
            StartMailboxAssociationCorrectionPropagation start => GovernedOperationAggregate.Handle(start, state, envelope),
            DelayMailboxAssociationCorrectionPropagation delayed => GovernedOperationAggregate.Handle(delayed, state, envelope),
            AcknowledgeMailboxAssociationCorrectionStoreInvalidated ack => GovernedOperationAggregate.Handle(ack, state, envelope),
            _ => throw new InvalidOperationException("Unexpected coordinator command"),
        };
        Commit(result);
    }

    /// <summary>Delivers a proof under the controlled owner's worker identity.</summary>
    internal async ValueTask<bool> CommitOwnerAsync(AcknowledgeMailboxAssociationCorrectionStoreInvalidated ack,
        string actor, long revision, long version, string evidence, CancellationToken token)
    {
        if (LateOwnerDelivery && UtcNow <= Manifest.EstimatedCompletionAtUtc)
        {
            UtcNow = Manifest.EstimatedCompletionAtUtc.AddSeconds(1);
        }
        var state = await ReadAsync(Request, token).ConfigureAwait(false);
        var item = Manifest.Items.Single(member => member.StoreKey == ack.StoreKey);
        CorrectionImpactProof outcome = new(item.ItemId, Manifest.OperationId, revision, item.SourceVersion,
            version, actor, evidence, string.Empty) { ObservedAtUtc = UtcNow };
        var proof = await outcome.RecordAsync(OwnerAudit ?? Audit, Manifest, ack, token).ConfigureAwait(false);
        if (proof is null || !Audit.Envelopes.Any(envelope => envelope.Decision == "allow" &&
            envelope.ActorId == actor && AssociationRoutingAudit.Digest(envelope) == proof.AuditDigest))
        {
            return false;
        }
        var admitted = ack with { ImpactProof = proof };
        var result = GovernedOperationAggregate.Handle(admitted, state, Envelope(nameof(AcknowledgeMailboxAssociationCorrectionStoreInvalidated), actor));
        if (!result.IsSuccess) { return false; }
        Commit(result);
        return true;
    }

    /// <inheritdoc />
    public ValueTask<string> ResolveCaseIdAsync(string tenantId, string projectId, string correlationId,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(NoCase || tenantId != Manifest.TenantId || projectId != Manifest.CorrectedProjectId ||
            correlationId != Manifest.CorrelationId ? string.Empty : "resolved-case");

    private void AppendLegacyCorrection(string source, MailboxEmailAssociationCorrected next)
    {
        const string schema = DaprCorrectionPropagationCoordinator.SchemaVersion;
        string id = DaprCorrectionPropagationCoordinator.CorrectionIdFor(next.AssociationId, 2);
        string workflow = DaprCorrectionPropagationCoordinator.WorkflowInstanceIdFor(next.TenantId, next.AssociationId, id, 2);
        var keys = CorrectionPropagationStoreKeys.RequiredM0;
        Append(next with
        {
            PriorProjectId = source, CorrectedProjectId = next.PriorProjectId, CandidateProjectIds = [source, next.PriorProjectId],
            SourceVersion = 2, CorrectionId = id, ImpactManifest = null,
            DecisionAudit = next.DecisionAudit! with
            {
                EnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FA3", ExpectedRevision = 1,
                DecisionSlotId = AssociationDecisionSlot.ForRound(next.AssociationId, 1), ImpactManifestDigest = null,
            },
        });
        Append(new MailboxAssociationCorrectionPropagationStarted(next.AssociationId, next.IntakeId, next.TenantId,
            next.SourceMailboxId, next.SourceConversationId, null, id, workflow, source, next.PriorProjectId, keys,
            UtcNow, UtcNow.AddMinutes(10), "operations", "wait-for-propagation", next.RedactionState, next.RetentionClass,
            2, schema, next.CorrelationId));
        foreach (var key in keys)
        {
            Append(new MailboxAssociationCorrectionStoreInvalidated(next.AssociationId, next.IntakeId, next.TenantId,
                next.SourceMailboxId, next.SourceConversationId, null, id, key, workflow, 2, source, next.PriorProjectId,
                UtcNow, UtcNow, "success", null, next.RedactionState, next.RetentionClass, schema, next.CorrelationId));
        }
        Append(new MailboxAssociationCorrectionPropagationCompleted(next.AssociationId, next.IntakeId, next.TenantId,
            next.SourceMailboxId, next.SourceConversationId, null, id, workflow, 2, source, next.PriorProjectId, keys,
            UtcNow, CorrectionPropagationStatuses.Complete, next.RedactionState, next.RetentionClass, schema, next.CorrelationId));
    }

    private CommandEnvelope Envelope(string type, string actor)
        => new("message", Manifest.TenantId, "chatbot", Manifest.AssociationId, type, [], Manifest.CorrelationId,
            null, actor, new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["actorId"] = actor,
                ["actorType"] = actor == CorrectionImpactManifest.Coordinator ? "system" : "service",
                ["surfaceOrigin"] = actor == CorrectionImpactManifest.Coordinator ? "workflow" : "worker",
                ["workflowInstanceId"] = Manifest.WorkflowInstanceId,
            });

    private void Commit(DomainResult result)
    {
        result.IsSuccess.ShouldBeTrue();
        foreach (var item in result.Events) { Append(item); }
    }

    private void Append(IEventPayload item)
        => _history.Add(new(_history.Count + 1, item.GetType().FullName!,
            JsonSerializer.SerializeToUtf8Bytes(item, item.GetType(), JsonSerializerOptions.Web), "json", 1,
            $"event-{_history.Count}", Manifest.CorrelationId, null, UtcNow, null));
}
