using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Streams;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Reads exact committed stream facts using the EventStore native-proof reader, never a read-model copy.</summary>
internal sealed class MailboxAssociationSourceReader(
    [FromKeyedServices(MailboxAssociationSourceReader.ReaderKey)] IAuthoritativeEventStreamReader source)
{
    /// <summary>The registered native-proof stream reader.</summary>
    public const string ReaderKey = "mailbox-association-native";

    /// <summary>Returns narrow scoring proof from the verified first capture, with no change to the read model.</summary>
    public async Task<MailboxAssociationScoringCapture?> ReadScoringCaptureAsync(
        string tenantId, string intakeId, CancellationToken cancellationToken)
    {
        if (!MailboxAssociationProjectionBinding.IsIntakeId(intakeId)) { return null; }
        AuthoritativeEventStream? stream = await ReadExactAsync(tenantId, intakeId, cancellationToken).ConfigureAwait(false);
        StreamReadEvent? first = stream?.Events.FirstOrDefault(static item => MailboxAssociationContextFold.IsCapture(item.EventTypeName));
        if (first is null) { return null; }

        MailboxAssociationContextView view = MailboxAssociationContextFold.Normalize(
            tenantId, intakeId, ToProjectionEvent(first), out var capture);
        DateTimeOffset? capturedAtUtc = view.Status == "current"
            ? capture.CapturedAtUtc ?? first.Timestamp
            : null;
        return new(view, capture.SourceContext, capture.ExternalSender, capture.Authenticity, capturedAtUtc);
    }

    /// <summary>Reads the immutable source record from the very same native proof used by association context.</summary>
    internal async Task<(Association.Intake.MailboxSourceRecord Record, string Fingerprint, long Sequence)?> ReadSourceRecordAsync(
        string tenantId, string intakeId, CancellationToken cancellationToken)
    {
        if (!MailboxAssociationProjectionBinding.IsIntakeId(intakeId)) { return null; }
        AuthoritativeEventStream? stream = await ReadExactAsync(tenantId, intakeId, cancellationToken).ConfigureAwait(false);
        StreamReadEvent? capture = stream?.Events.FirstOrDefault(static item => MailboxAssociationContextFold.IsCapture(item.EventTypeName));
        if (capture is null || MailboxAssociationContextFold.Normalize(tenantId, intakeId, ToProjectionEvent(capture)).Status != "current")
        {
            return null;
        }

        Association.Intake.MailboxMessageIntakeCaptured? recorded =
            JsonSerializer.Deserialize<Association.Intake.MailboxMessageIntakeCaptured>(capture.Payload, JsonSerializerOptions.Web);
        return recorded is null ? null : (Association.Intake.MailboxSourceRecord.FromCaptured(recorded),
            EventStorePayloadFingerprint.Compute(capture.Payload), capture.SequenceNumber);
    }

    /// <summary>Checks every supplied capture in one committed read and independently selects the immutable first capture.</summary>
    public async Task<(MailboxAssociationContextView? Capture, bool ConflictingDelivery)> VerifyDeliveryAsync(
        string tenantId, string intakeId, IReadOnlyList<ProjectionEventDto> deliveries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(deliveries);
        AuthoritativeEventStream? stream = await ReadExactAsync(tenantId, intakeId, cancellationToken).ConfigureAwait(false);
        if (stream is null) { return default; }
        foreach (ProjectionEventDto delivery in deliveries)
        {
            if (delivery.SequenceNumber <= 0 || delivery.SequenceNumber > stream.Head ||
                !SameEvent(stream.Events[(int)delivery.SequenceNumber - 1], delivery))
            {
                return (null, true);
            }
        }

        return (FirstCapture(stream, tenantId, intakeId), false);
    }

    /// <summary>Matches the SDK's exact raw delivery fingerprint and metadata against the committed event.</summary>
    public async Task<(MailboxAssociationContextView? Capture, bool ConflictingDelivery)> VerifyDeliveryAsync(
        EventStoreDomainEventContext delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        AuthoritativeEventStream? stream = await ReadExactAsync(delivery.TenantId, delivery.AggregateId, cancellationToken).ConfigureAwait(false);
        if (stream is null) { return default; }
        if (delivery.SequenceNumber <= 0 || delivery.SequenceNumber > stream.Head) { return (null, true); }

        StreamReadEvent committed = stream.Events[(int)delivery.SequenceNumber - 1];
        if (committed.EventTypeName != delivery.EventType || committed.SerializationFormat != "json" || committed.MessageId != delivery.MessageId ||
            committed.Timestamp != delivery.Timestamp || (committed.CorrelationId ?? string.Empty) != delivery.CorrelationId ||
            EventStorePayloadFingerprint.Compute(committed.Payload) != delivery.PayloadFingerprint)
        {
            return (null, true);
        }

        return (FirstCapture(stream, delivery.TenantId, delivery.AggregateId), false);
    }

    private static MailboxAssociationContextView? FirstCapture(AuthoritativeEventStream? stream, string tenantId, string intakeId)
    {
        StreamReadEvent? capture = stream?.Events.FirstOrDefault(static item => MailboxAssociationContextFold.IsCapture(item.EventTypeName));
        return capture is null ? null : MailboxAssociationContextFold.Normalize(tenantId, intakeId, ToProjectionEvent(capture));
    }

    /// <summary>Proves the rebuild prefix is the exact current EventStore event set before projecting any content.</summary>
    public async Task<bool> IsExactReplayAsync(ProjectionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        AuthoritativeEventStream? stream = await ReadExactAsync(request.TenantId, request.AggregateId, cancellationToken).ConfigureAwait(false);
        return stream is not null && stream.Head == request.RebuildSourceHeadSequence &&
            stream.Events.Count == request.Events.Length && stream.Events.Zip(request.Events).All(static pair => SameEvent(pair.First, pair.Second));
    }

    /// <summary>Checks an exact association-to-intake link in canonical events rather than trusting a pointer in a view.</summary>
    public async Task<bool> IsAssociationLinkedAsync(string tenantId, string associationId, string intakeId, CancellationToken cancellationToken)
    {
        if (!MailboxAssociationProjectionBinding.IsIntakeId(intakeId) || !MailboxAssociationProjectionBinding.IsIntakeId(associationId) || associationId == intakeId)
        {
            return false;
        }

        AuthoritativeEventStream? stream = await ReadExactAsync(tenantId, associationId, cancellationToken).ConfigureAwait(false);
        if (stream is null) { return false; }
        // Check the original committed association creation/evidence event. Corrections can replace targets,
        // but cannot change the mailbox intake on this stream.
        foreach (StreamReadEvent item in stream.Events)
        {
            if (item.SerializationFormat != "json") { continue; }
            if (MailboxAssociationContextFold.ExactType(item.EventTypeName, AssociationProjectionTranslator.CandidatesGeneratedEventType) ||
                MailboxAssociationContextFold.ExactType(item.EventTypeName, AssociationProjectionTranslator.AutoAssociatedEventType) ||
                MailboxAssociationContextFold.ExactType(item.EventTypeName, AssociationProjectionTranslator.FailedClosedEventType) ||
                MailboxAssociationContextFold.ExactType(item.EventTypeName, AssociationProjectionTranslator.DecisionNeedsReviewEventType) ||
                MailboxAssociationContextFold.ExactType(item.EventTypeName, AssociationProjectionTranslator.DecisionSkippedEventType) ||
                MailboxAssociationContextFold.ExactType(item.EventTypeName, AssociationProjectionTranslator.DecisionFailedEventType) ||
                MailboxAssociationContextFold.ExactType(item.EventTypeName, AssociationProjectionTranslator.AssociationReprocessedEventType))
            {
                using JsonDocument document = JsonDocument.Parse(item.Payload);
                return MatchesLink(document.RootElement, tenantId, associationId, intakeId);
            }
        }

        return false;
    }

    /// <summary>Replays the exact association stream before dispatch. Unsupported or incomplete history cannot authorize a decision.</summary>
    internal async Task<Operations.GovernedOperationState?> ReadDecisionStateAsync(
        string tenant, string association, long? expected, CancellationToken token,
        (List<AssociationCorrectionHistoryEntry> Entries, HashSet<string> Projects)? history = null)
    {
        AuthoritativeEventStream? stream = await ReadExactAsync(tenant, association, token).ConfigureAwait(false);
        if (stream is null || (expected.HasValue && stream.Head != expected.Value)) { return null; }

        Operations.GovernedOperationState state = new();
        long incidentRevision = 0;
        int manifestGenerations = 0;
        MailboxEmailAssociationCorrected? previous = null;
        foreach (StreamReadEvent item in stream.Events)
        {
            if (item.SerializationFormat != "json" || item.Payload.Length is 0 or > 1_048_576) { return null; }
            string type = item.EventTypeName.Split(',', 2)[0];
            using JsonDocument document = JsonDocument.Parse(item.Payload);
            if (state.AssociationDecisionSource is { } original && !MatchesLink(document.RootElement, tenant, association, original.IntakeId))
            {
                return null;
            }

            T Read<T>() => document.RootElement.Deserialize<T>(JsonSerializerOptions.Web)!;
            if (type == typeof(MailboxAssociationCandidatesGenerated).FullName) { state.Apply(Read<MailboxAssociationCandidatesGenerated>()); }
            else if (type == typeof(MailboxAssociationScoringFailedClosed).FullName) { state.Apply(Read<MailboxAssociationScoringFailedClosed>()); }
            else if (type == typeof(MailboxEmailAssociationConfirmed).FullName) { state.Apply(Read<MailboxEmailAssociationConfirmed>()); }
            else if (type == typeof(MailboxEmailAssociationRejected).FullName) { state.Apply(Read<MailboxEmailAssociationRejected>()); }
            else if (type == typeof(MailboxEmailAssociationDeferred).FullName) { state.Apply(Read<MailboxEmailAssociationDeferred>()); }
            else if (type == typeof(MailboxEmailAssociationMarkedNeedsReview).FullName) { state.Apply(Read<MailboxEmailAssociationMarkedNeedsReview>()); }
            else if (type == typeof(MailboxEmailAssociationResumed).FullName) { state.Apply(Read<MailboxEmailAssociationResumed>()); }
            else if (type == typeof(MailboxEmailAssociationSkipped).FullName) { state.Apply(Read<MailboxEmailAssociationSkipped>()); }
            else if (type == typeof(MailboxEmailAssociationFailed).FullName) { state.Apply(Read<MailboxEmailAssociationFailed>()); }
            else if (type == typeof(MailboxEmailAssociationReprocessed).FullName) { state.Apply(Read<MailboxEmailAssociationReprocessed>()); }
            else if (type == typeof(MailboxAssociationAnnotated).FullName) { state.Apply(Read<MailboxAssociationAnnotated>()); }
            else if (type == typeof(MailboxEmailAssociatedToProject).FullName) { state.Apply(Read<MailboxEmailAssociatedToProject>()); }
            else if (type == typeof(MailboxEmailAssociationCorrected).FullName)
            {
                var correction = Read<MailboxEmailAssociationCorrected>();
                // Legacy endpoints still require grants even though their receipts predate manifests.
                if (history is { } prior && previous is not null)
                {
                    prior.Projects.Add(previous.PriorProjectId);
                    prior.Projects.Add(previous.CorrectedProjectId);
                    if (state.CorrectionImpactManifest is { } past && state.CorrectionPropagationCompletedAtUtc is { } completed)
                    {
                        prior.Entries.Add(PreviousCorrection(state, past, incidentRevision, completed));
                    }
                }
                incidentRevision = 0;
                state.Apply(correction);
                previous = correction;
                // Only a prefix can predate manifests. A missing, invalid or replayed inventory
                // after the first bound correction invalidates the entire optional history.
                if (history is not null && (manifestGenerations > 0 || correction.ImpactManifest is not null ||
                    correction.DecisionAudit?.ImpactManifestDigest is not null))
                {
                    if (state.CorrectionImpactManifest?.SourceVersion != item.SequenceNumber) { return null; }
                    manifestGenerations++;
                }
            }
            else if (type == typeof(MailboxAssociationCorrectionPropagationStarted).FullName) { state.Apply(Read<MailboxAssociationCorrectionPropagationStarted>()); }
            else if (type == typeof(MailboxAssociationCorrectionStoreInvalidated).FullName) { state.Apply(Read<MailboxAssociationCorrectionStoreInvalidated>()); }
            else if (type == typeof(MailboxAssociationCorrectionPropagationDelayed).FullName)
            {
                var delay = Read<MailboxAssociationCorrectionPropagationDelayed>();
                state.Apply(delay);
                if (ReferenceEquals(state.CorrectionIncident, delay)) { incidentRevision = item.SequenceNumber; }
            }
            else if (type == typeof(MailboxAssociationCorrectionPropagationCompleted).FullName) { state.Apply(Read<MailboxAssociationCorrectionPropagationCompleted>()); }
            else { return null; }
            if (state.AssociationDecisionSource is not { } sourceSnapshot ||
                sourceSnapshot.TenantId != tenant || sourceSnapshot.AssociationId != association)
            {
                return null;
            }
        }

        if (history is { } replay && replay.Entries.Count != manifestGenerations - 1) { return null; }
        return state;
    }

    private static AssociationStreamExplanationContext? ExtractExplanationContext(AuthoritativeEventStream stream, string intakeId)
    {
        List<(ProjectConversationReviewHistoryEntry Entry, string[] Projects)> notes = [];
        Dictionary<string, string[]> targets = new(StringComparer.Ordinal);

        void RecordNote(string association, string envelope, AssociationDecisionAudit? audit, string? text,
            string? posture, DateTimeOffset at, string actor, string correlation)
        {
            if (audit is not { ActorType: "human", Origin: "ui" } || audit.ActorId != actor ||
                audit.CorrelationId != correlation || !targets.TryGetValue(envelope, out var projects) ||
                ConversationWorkflowHistory.SafeToken(actor) is null || at == default)
            {
                return;
            }

            string? rationale = posture == "metadata_only" && AssociationNotePolicy.TryNormalize(text, out string? normalized) &&
                !string.IsNullOrWhiteSpace(normalized) && !normalized.Contains('@') ? normalized : null;
            notes.Add((new("association", association, "review-note", null, audit.ActorType, actor,
                at.ToUniversalTime(), audit.Origin, correlation, audit.EnvelopeId,
                rationale is null ? "redacted" : "metadata_only", "annotation_recorded")
            {
                State = "recorded", IsTerminal = true, SafeNextAction = "view-history", PredecessorId = envelope,
                DecisionSlotId = audit.DecisionSlotId, Rationale = rationale,
            }, projects));
        }

        double? activeHighThreshold = null;
        IReadOnlyList<Contracts.Enums.AssociationSignalClass>? requiredEvidence = null;
        AssociationDecisionSummary? firstCommittedDecision = null;
        int committedDecisionCount = 0;
        string? latestDecisionEnvelopeId = null;
        HashSet<string> latestDecisionProjects = new(StringComparer.Ordinal);
        string? latestRationaleText = null;
        string? latestRationaleRedactionState = null;
        HashSet<string> latestRationaleProjects = new(StringComparer.Ordinal);

        try
        {
            foreach (StreamReadEvent item in stream.Events)
            {
                if (item.SerializationFormat != "json" || item.Payload.Length is 0 or > 1_048_576)
                {
                    continue;
                }

                string type = item.EventTypeName.Split(',', 2)[0];
                using JsonDocument document = JsonDocument.Parse(item.Payload);
                T? TryRead<T>()
                {
                    try { return document.RootElement.Deserialize<T>(JsonSerializerOptions.Web); }
                    catch (JsonException) { return default; }
                }

                if (type == typeof(MailboxAssociationCandidatesGenerated).FullName)
                {
                    if (TryRead<MailboxAssociationCandidatesGenerated>() is { } generated)
                    {
                        activeHighThreshold ??= generated.Thresholds?.THigh;
                        if (generated.RoutingAudit?.RequiredEvidence is { Count: > 0 } required)
                        {
                            requiredEvidence = required;
                        }
                    }
                }
                else if (type == typeof(MailboxEmailAssociatedToProject).FullName)
                {
                    if (TryRead<MailboxEmailAssociatedToProject>() is { } associated)
                    {
                        activeHighThreshold = associated.ActiveHighThreshold ?? activeHighThreshold;
                        if (associated.RoutingAudit?.RequiredEvidence is { Count: > 0 } required)
                        {
                            requiredEvidence = required;
                        }

                        committedDecisionCount++;
                        firstCommittedDecision ??= new AssociationDecisionSummary(
                            Contracts.Enums.AssociationScoringOutcome.AutoAssociated,
                            associated.ThresholdBand,
                            associated.ConfidenceScore,
                            associated.ThresholdPolicyVersion ?? string.Empty,
                            associated.DerivationKernelVersion ?? string.Empty,
                            associated.DecidedAt != default ? associated.DecidedAt : associated.DetectedAt,
                            string.IsNullOrWhiteSpace(associated.RedactionState) ? "metadata_only" : associated.RedactionState,
                            associated.ReasonCodes is { Count: > 0 } reasons ? reasons : [Contracts.Enums.AssociationReasonCode.RequiredEvidencePresent],
                            Contracts.Enums.AssociationDecisionKind.Associate,
                            associated.ActorId,
                            associated.ActorType,
                            associated.RoutingAudit?.OperationId,
                            associated.ProjectId);
                    }
                }
                else if (type == typeof(MailboxEmailAssociationConfirmed).FullName)
                {
                    if (TryRead<MailboxEmailAssociationConfirmed>() is { } confirmed)
                    {
                        committedDecisionCount++;
                        firstCommittedDecision ??= new AssociationDecisionSummary(
                            Contracts.Enums.AssociationScoringOutcome.CandidatesGenerated,
                            confirmed.ThresholdBand,
                            confirmed.ConfidenceScore,
                            confirmed.ThresholdPolicyVersion ?? string.Empty,
                            confirmed.DerivationKernelVersion ?? string.Empty,
                            confirmed.DecidedAt != default ? confirmed.DecidedAt : confirmed.DetectedAt,
                            string.IsNullOrWhiteSpace(confirmed.RedactionState) ? "metadata_only" : confirmed.RedactionState,
                            confirmed.ReasonCodes is { Count: > 0 } reasons ? reasons : [Contracts.Enums.AssociationReasonCode.RequiredEvidencePresent],
                            confirmed.DecisionKind,
                            confirmed.ActorId,
                            confirmed.ActorType,
                            confirmed.DecisionAudit?.EnvelopeId,
                            confirmed.ProjectId);

                        // Reset rationale state on each new decision so earlier rationales never leak forward.
                        latestDecisionEnvelopeId = confirmed.DecisionAudit?.EnvelopeId;
                        latestDecisionProjects = new HashSet<string>(StringComparer.Ordinal);
                        if (!string.IsNullOrWhiteSpace(confirmed.ProjectId))
                        {
                            latestDecisionProjects.Add(confirmed.ProjectId);
                        }

                        latestRationaleText = null;
                        latestRationaleRedactionState = null;
                        latestRationaleProjects = new HashSet<string>(StringComparer.Ordinal);

                        if (latestDecisionEnvelopeId is not null && latestDecisionProjects.Count == 1)
                        {
                            targets[latestDecisionEnvelopeId] = [confirmed.ProjectId];
                            if (confirmed.DecisionNote is not null)
                            {
                                RecordNote(confirmed.AssociationId, latestDecisionEnvelopeId, confirmed.DecisionAudit,
                                    confirmed.DecisionNote, confirmed.DecisionNoteRedactionState, confirmed.DecidedAt,
                                    confirmed.ActorId, confirmed.CorrelationId);
                            }
                        }

                        if (AssociationNotePolicy.TryNormalize(confirmed.DecisionNote, out string? normalized) &&
                            !string.IsNullOrWhiteSpace(normalized))
                        {
                            latestRationaleText = normalized;
                            latestRationaleRedactionState = confirmed.DecisionNoteRedactionState;
                            latestRationaleProjects = new HashSet<string>(latestDecisionProjects, StringComparer.Ordinal);
                        }
                    }
                }
                else if (type == typeof(MailboxEmailAssociationCorrected).FullName)
                {
                    if (TryRead<MailboxEmailAssociationCorrected>() is { } corrected)
                    {
                        committedDecisionCount++;
                        // Reset rationale state on each new correction so earlier rationales never leak forward.
                        latestDecisionEnvelopeId = corrected.DecisionAudit?.EnvelopeId;
                        latestDecisionProjects = new HashSet<string>(StringComparer.Ordinal);
                        if (!string.IsNullOrWhiteSpace(corrected.PriorProjectId))
                        {
                            latestDecisionProjects.Add(corrected.PriorProjectId);
                        }

                        if (!string.IsNullOrWhiteSpace(corrected.CorrectedProjectId))
                        {
                            latestDecisionProjects.Add(corrected.CorrectedProjectId);
                        }

                        latestRationaleText = null;
                        latestRationaleRedactionState = null;
                        latestRationaleProjects = new HashSet<string>(StringComparer.Ordinal);

                        if (latestDecisionEnvelopeId is not null && latestDecisionProjects.Count == 2)
                        {
                            targets[latestDecisionEnvelopeId] = [corrected.PriorProjectId, corrected.CorrectedProjectId];
                            if (corrected.CorrectionRationale is not null)
                            {
                                RecordNote(corrected.AssociationId, latestDecisionEnvelopeId, corrected.DecisionAudit,
                                    corrected.CorrectionRationale, corrected.CorrectionRationaleRedactionState, corrected.CorrectedAt,
                                    corrected.ActorId, corrected.CorrelationId);
                            }
                        }

                        if (AssociationNotePolicy.TryNormalize(corrected.CorrectionRationale, out string? normalized) &&
                            !string.IsNullOrWhiteSpace(normalized))
                        {
                            latestRationaleText = normalized;
                            latestRationaleRedactionState = corrected.CorrectionRationaleRedactionState;
                            latestRationaleProjects = new HashSet<string>(latestDecisionProjects, StringComparer.Ordinal);
                        }
                    }
                }
                else if (type == typeof(MailboxAssociationAnnotated).FullName)
                {
                    var annotated = TryRead<MailboxAssociationAnnotated>();
                    if (annotated is { EnvelopeId: not null, RedactionState: "metadata_only" } &&
                        annotated.TenantId == stream.Identity.TenantId && annotated.AssociationId == stream.Identity.AggregateId &&
                        annotated.IntakeId == intakeId && annotated.SourceVersion == item.SequenceNumber &&
                        annotated.DecisionAudit?.NoteReference == annotated.NoteReference)
                    {
                        RecordNote(annotated.AssociationId, annotated.EnvelopeId, annotated.DecisionAudit,
                            annotated.Rationale, annotated.RedactionState, annotated.AnnotatedAt, annotated.ActorId, annotated.CorrelationId);
                    }

                    if (annotated is not null &&
                        !string.IsNullOrWhiteSpace(latestDecisionEnvelopeId) &&
                        string.Equals(annotated.EnvelopeId, latestDecisionEnvelopeId, StringComparison.Ordinal) &&
                        AssociationNotePolicy.TryNormalize(annotated.Rationale, out string? normalized) &&
                        !string.IsNullOrWhiteSpace(normalized))
                    {
                        latestRationaleText = normalized;
                        latestRationaleRedactionState = annotated.RedactionState;
                        latestRationaleProjects = new HashSet<string>(latestDecisionProjects, StringComparer.Ordinal);
                    }
                }
                else if (type == typeof(MailboxEmailAssociationResumed).FullName)
                {
                    if (TryRead<MailboxEmailAssociationResumed>() is { } resumed)
                    {
                        activeHighThreshold = resumed.RescoredThresholds?.THigh ?? activeHighThreshold;
                        if (resumed.RescoredRequiredEvidence is { Count: > 0 } required)
                        {
                            requiredEvidence = required;
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return new AssociationStreamExplanationContext(
            activeHighThreshold,
            requiredEvidence,
            committedDecisionCount > 1 ? firstCommittedDecision : null,
            latestRationaleText,
            latestRationaleRedactionState,
            latestRationaleProjects)
        {
            Notes = notes,
        };
    }

    private static AssociationCorrectionHistoryEntry PreviousCorrection(Operations.GovernedOperationState state,
        CorrectionImpactManifest plan, long incidentRevision, DateTimeOffset completed)
    {
        var attempts = state.CorrectionAttempts.ToLookup(attempt => attempt.StoreKey, StringComparer.Ordinal);
        var items = plan.Items.Select(member => new AssociationCorrectionItem(member.ItemId, member.Kind, member.Owner,
            member.SourceVersion, member.RequiredOutcome, state.CorrectionPropagationStores[member.StoreKey].Outcome,
            [.. attempts[member.StoreKey].Select(attempt => new AssociationCorrectionAttempt(
                attempt.ImpactProof!.ExpectedRevision + 1, attempt.StartedAtUtc, attempt.CompletedAtUtc,
                attempt.ImpactProof.OldSourceVersion, attempt.ImpactProof.NewSourceVersion, attempt.Outcome))])).ToArray();
        AssociationCorrectionIncident[] incidents = state.CorrectionIncident is { } incident
            ? [new(plan.IncidentId, "P2", incidentRevision, incident.DelayedAtUtc, incident.ResponsibleOwnerRole, incident.NextSafeAction)] : [];
        return new(plan.AssociationId, plan.CorrectionId, plan.PriorProjectId, plan.CorrectedProjectId,
            plan.OperationId, plan.CorrelationId, plan.EstimatedCompletionAtUtc,
            new(plan.SourceVersion, plan.StartedAtUtc, items, incidents, completed));
    }

    /// <summary>Checks the native stream head before submitting a delayed result. The aggregate repeats the fence.</summary>
    internal async Task<bool> IsPendingAsync(string associationId, string intakeId, AssociationRoutingAudit delivery,
        CancellationToken cancellationToken)
    {
        AuthoritativeEventStream? stream = await ReadExactAsync(delivery.TenantId, associationId, cancellationToken).ConfigureAwait(false);
        if (stream is null || stream.Head != delivery.ExpectedRevision || stream.Head <= 0 ||
            stream.Events[^1] is not { SerializationFormat: "json" } item ||
            !MailboxAssociationContextFold.ExactType(item.EventTypeName, AssociationProjectionTranslator.FailedClosedEventType))
        {
            return false;
        }

        MailboxAssociationScoringFailedClosed? prior = JsonSerializer.Deserialize<MailboxAssociationScoringFailedClosed>(
            item.Payload, JsonSerializerOptions.Web);
        return prior?.RoutingAudit is { } pending && prior.SourceVersion == stream.Head &&
            prior.LifecycleState == Contracts.Enums.LifecycleState.NeedsReview && prior.AssociationId == associationId &&
            prior.IntakeId == intakeId && prior.TenantId == delivery.TenantId && prior.CorrelationId == delivery.CorrelationId &&
            delivery.Completes(pending);
    }

    /// <summary>Extracts bounded scope from canonical events before reading the derived candidate view.</summary>
    internal async Task<AssociationRoutingScope?> ReadRoutingScopeAsync(
        string tenantId, string associationId, CancellationToken cancellationToken)
        => (await ReadRoutingScopeStateAsync(tenantId, associationId, cancellationToken).ConfigureAwait(false)).Scope;

    /// <summary>Extracts bounded scope and distinguishes verified-empty streams from unavailable or corrupt reads.</summary>
    internal async Task<(AssociationRoutingScopeLookupStatus Status, AssociationRoutingScope? Scope)> ReadRoutingScopeStateAsync(
        string tenantId, string associationId, CancellationToken cancellationToken)
    {
        if (!MailboxAssociationProjectionBinding.IsIntakeId(associationId))
        {
            return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null);
        }

        var identity = new AggregateIdentity(tenantId, MailboxAssociationProjectionBinding.Domain, associationId);
        if (identity.TenantId != tenantId || tenantId == "system")
        {
            return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null);
        }

        AuthoritativeStreamReadResult result = await source.ReadAsync(identity, cancellationToken).ConfigureAwait(false);
        if (!result.IsAuthoritative || result.Stream is not { } stream || stream.Identity != identity ||
            stream.NativeProof is { Erased: true })
        {
            return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null);
        }

        if (stream.Head == 0)
        {
            return stream.Events.Count == 0 &&
                stream.NativeProof is { Erased: false, RetainedFloor: 1 } emptyProof &&
                NativeSourceProofCodec.IsValid(emptyProof, identity, head: 0, floor: 1)
                ? (AssociationRoutingScopeLookupStatus.VerifiedEmpty, null)
                : (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null);
        }

        if (stream.Head != stream.Events.Count ||
            stream.Events.Where(static (item, index) => item.SequenceNumber != index + 1L).Any())
        {
            return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null);
        }

        if (stream.NativeProof is { } nonEmptyProof &&
            (nonEmptyProof.RetainedFloor != 1 ||
             !NativeSourceProofCodec.IsValid(nonEmptyProof, identity, head: stream.Head, floor: 1)))
        {
            return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null);
        }

        string? intakeId = null;
        string? currentProjectId = null;
        int correctionCount = 0;
        HashSet<string> projects = new(StringComparer.Ordinal);
        // Only association lifecycle events establish these resource references; other events cannot widen the set.
        foreach (StreamReadEvent item in stream.Events)
        {
            string type = item.EventTypeName.Split(',', 2)[0];
            if (type != AssociationProjectionTranslator.CandidatesGeneratedEventType &&
                type != AssociationProjectionTranslator.AutoAssociatedEventType &&
                type != AssociationProjectionTranslator.FailedClosedEventType &&
                type != AssociationProjectionTranslator.DecisionConfirmedEventType &&
                type != AssociationProjectionTranslator.DecisionRejectedEventType &&
                type != AssociationProjectionTranslator.DecisionDeferredEventType &&
                type != AssociationProjectionTranslator.DecisionNeedsReviewEventType &&
                type != AssociationProjectionTranslator.DecisionResumedEventType &&
                type != AssociationProjectionTranslator.DecisionSkippedEventType &&
                type != AssociationProjectionTranslator.DecisionFailedEventType &&
                type != AssociationProjectionTranslator.AssociationReprocessedEventType &&
                type != AssociationProjectionTranslator.CorrectionAcceptedEventType)
            {
                continue;
            }

            if (item.SerializationFormat != "json" || item.Payload.Length is 0 or > 1_048_576) { return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null); }
            using JsonDocument document = JsonDocument.Parse(item.Payload);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Property(root, "TenantId")?.GetString() != tenantId ||
                Property(root, "AssociationId")?.GetString() != associationId ||
                Property(root, "IntakeId")?.GetString() is not { } exactIntake ||
                !MailboxAssociationProjectionBinding.IsIntakeId(exactIntake) || exactIntake == associationId ||
                (intakeId is not null && intakeId != exactIntake))
            {
                return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null);
            }

            intakeId = exactIntake;
            currentProjectId = type == AssociationProjectionTranslator.CorrectionAcceptedEventType
                ? Property(root, "CorrectedProjectId")?.GetString()
                : type == AssociationProjectionTranslator.DecisionConfirmedEventType || type == AssociationProjectionTranslator.AutoAssociatedEventType
                    ? Property(root, "ProjectId")?.GetString()
                    : null;
            if (type == AssociationProjectionTranslator.DecisionConfirmedEventType)
            {
                // A confirmation replaces the review set, including flattened alternatives on legacy events.
                projects.Clear();
                if (!Add(Property(root, "ProjectId")?.GetString())) { return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null); }
                continue;
            }

            if (type == AssociationProjectionTranslator.CorrectionAcceptedEventType)
            {
                correctionCount++;
                // A reassignment supersedes earlier endpoints and any flattened legacy alternatives.
                projects.Clear();
                if (!Add(Property(root, "PriorProjectId")?.GetString()) ||
                    !Add(Property(root, "CorrectedProjectId")?.GetString()) || projects.Count != 2) { return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null); }
                continue;
            }

            foreach (string field in new[] { "ProjectId", "PriorProjectId", "CorrectedProjectId" })
            {
                if (Property(root, field) is { ValueKind: not JsonValueKind.Null } project && !Add(project.GetString())) { return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null); }
            }

            if (Property(root, "CandidateProjectIds") is { ValueKind: not JsonValueKind.Null } candidateIds)
            {
                foreach (JsonElement id in candidateIds.EnumerateArray()) { if (!Add(id.GetString())) { return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null); } }
            }

            foreach (string field in new[] { "Candidates", "Exclusions" })
            {
                if (Property(root, field) is not { ValueKind: not JsonValueKind.Null } entries) { continue; }
                foreach (JsonElement entry in entries.EnumerateArray())
                {
                    if (!Add(Property(entry, "ProjectId")?.GetString())) { return (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null); }
                }
            }
        }

        return intakeId is null
            ? (AssociationRoutingScopeLookupStatus.UnavailableOrCorrupt, null)
            : (AssociationRoutingScopeLookupStatus.Scope, new AssociationRoutingScope(intakeId, projects, stream.Head, currentProjectId)
            {
                CorrectionCount = correctionCount,
                ExplanationContext = ExtractExplanationContext(stream, intakeId),
            });

        bool Add(string? project)
        {
            if (!Audit.AuditMetadata.IsSafeStableIdentifier(project) || project == "*" || project!.Contains('@', StringComparison.Ordinal))
            {
                return false;
            }

            _ = projects.Add(project);
            return projects.Count <= AssociationRoutingScope.MaximumProjects;
        }
    }

    private static bool MatchesLink(JsonElement root, string tenant, string association, string intake)
        => root.ValueKind == JsonValueKind.Object && Property(root, "TenantId")?.GetString() == tenant &&
            Property(root, "AssociationId")?.GetString() == association && Property(root, "IntakeId")?.GetString() == intake;

    private static JsonElement? Property(JsonElement element, string property)
    {
        JsonElement? value = null;
        foreach (JsonProperty candidate in element.EnumerateObject())
        {
            if (!candidate.Name.Equals(property, StringComparison.OrdinalIgnoreCase)) { continue; }
            if (value is not null) { throw new InvalidDataException("conflicting-association-scope"); }
            value = candidate.Value;
        }

        return value;
    }

    private async Task<AuthoritativeEventStream?> ReadExactAsync(string tenantId, string aggregateId, CancellationToken cancellationToken)
    {
        var identity = new AggregateIdentity(tenantId, MailboxAssociationProjectionBinding.Domain, aggregateId);
        if (identity.TenantId != tenantId || tenantId == "system") { return null; }
        AuthoritativeStreamReadResult result = await source.ReadAsync(identity, cancellationToken).ConfigureAwait(false);
        return result.IsAuthoritative && result.Stream is { } stream && stream.Identity == identity &&
            stream.Head == stream.Events.Count && !stream.Events.Where(static (item, index) => item.SequenceNumber != index + 1L).Any() ? stream : null;
    }

    private static ProjectionEventDto ToProjectionEvent(StreamReadEvent item)
        => new(item.EventTypeName, item.Payload, item.SerializationFormat, item.SequenceNumber, item.Timestamp,
            item.CorrelationId ?? string.Empty, item.MessageId);

    private static bool SameEvent(StreamReadEvent source, ProjectionEventDto delivery)
        => source.SequenceNumber == delivery.SequenceNumber && source.MessageId == delivery.MessageId &&
            source.EventTypeName.Split(',', 2)[0] == delivery.EventTypeName.Split(',', 2)[0] &&
            source.SerializationFormat == delivery.SerializationFormat && source.Timestamp == delivery.Timestamp &&
            (source.CorrelationId ?? string.Empty) == delivery.CorrelationId && source.Payload.AsSpan().SequenceEqual(delivery.Payload);
}
