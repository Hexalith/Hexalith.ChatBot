using System.Collections.Concurrent;
using Hexalith.ChatBot.Server.Governance.Conversations;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed class InMemoryProjectConversationProjectionStore : IProjectConversationProjectionStore
{
    private readonly ConcurrentDictionary<string, ProjectConversationItemView> _items = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ProjectConversationSourceEmailView> _sourceEmails = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ParticipantResolutionView> _participants = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ProjectConversationAttachmentSetView> _attachments = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ApprovalEventView> _approvalRequests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ApprovalEventView> _approvalEvents = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, FailureStateEventView> _failureEvents = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, AiOutcomeEventView> _aiOutcomeEvents = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, AiActionProposalRecord> _aiActionProposals = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskIntentRecord> _taskIntents = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _participantsByIntake = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _attachmentsByIntake = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _approvalItemsByApproval = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _itemsByIntake = new(StringComparer.Ordinal);
    private readonly IProjectConversationChangePublisher _changePublisher;
    private readonly ISystemClock? _clock;

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemoryProjectConversationProjectionStore"/> class.
    /// </summary>
    /// <param name="changePublisher">
    /// Optional Story 10.6b transport publisher. When omitted (direct unit construction) the no-op publisher is used so
    /// no projection-changed signal is emitted; DI injects the configured publisher.
    /// </param>
    /// <param name="clock">Optional UTC clock used to stamp <see cref="ProjectConversationItemView.ProjectedAtUtc"/>.</param>
    public InMemoryProjectConversationProjectionStore(
        IProjectConversationChangePublisher? changePublisher = null,
        ISystemClock? clock = null)
    {
        _changePublisher = changePublisher ?? NoOpProjectConversationChangePublisher.Instance;
        _clock = clock;
    }

    public async Task UpsertAsync(ProjectConversationItemView item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        cancellationToken.ThrowIfCancellationRequested();

        if (ProjectConversationItemView.IsSourceEmailEnrichableKind(item.Kind) &&
            _sourceEmails.TryGetValue(ProjectConversationSourceEmailView.KeyFor(item.TenantId, item.IntakeId), out ProjectConversationSourceEmailView? source))
        {
            item = item.WithSourceEmail(source);
        }

        string key = ProjectConversationItemView.KeyFor(item.TenantId, item.ProjectId, item.ItemId);
        bool written = false;
        ProjectConversationItemView effective = _items.AddOrUpdate(
            key,
            (_, incoming) =>
            {
                written = true;
                return incoming.WithProjectedAt(null, _clock);
            },
            (_, existing, incoming) =>
            {
                if (!ProjectConversationItemView.ShouldReplace(existing, incoming) || existing.IsEquivalentTo(incoming))
                {
                    written = false;
                    return existing;
                }

                written = true;
                return incoming.PreserveReviews(existing).WithProjectedAt(existing, _clock);
            },
            item);
        if (!written)
        {
            return;
        }

        item = effective;
        _ = _itemsByIntake
            .GetOrAdd(IntakeIndexKeyFor(item.TenantId, item.IntakeId), static _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))
            .TryAdd(key, 0);
        if (ProjectConversationItemView.IsAssociationContextKind(item.Kind) &&
            _participantsByIntake.TryGetValue(IntakeIndexKeyFor(item.TenantId, item.IntakeId), out ConcurrentDictionary<string, byte>? participantKeys))
        {
            foreach (string participantKey in participantKeys.Keys)
            {
                if (_participants.TryGetValue(participantKey, out ParticipantResolutionView? participant))
                {
                    UpsertMaterializedParticipant(participant, item);
                }
            }
        }
        if (ProjectConversationItemView.IsAssociationContextKind(item.Kind) &&
            _attachmentsByIntake.TryGetValue(IntakeIndexKeyFor(item.TenantId, item.IntakeId), out ConcurrentDictionary<string, byte>? attachmentKeys))
        {
            foreach (string attachmentKey in attachmentKeys.Keys)
            {
                if (_attachments.TryGetValue(attachmentKey, out ProjectConversationAttachmentSetView? attachmentSet))
                {
                    UpsertMaterializedAttachments(attachmentSet, item);
                }
            }
        }

        await _changePublisher
            .PublishProjectConversationProjectionChangedAsync(item.TenantId, item.SourceVersion, item.CorrelationId, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<ProjectConversationSourceEmailView?> GetSourceEmailAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _sourceEmails.TryGetValue(ProjectConversationSourceEmailView.KeyFor(tenantId, intakeId), out ProjectConversationSourceEmailView? source);
        return Task.FromResult(source);
    }

    /// <inheritdoc />
    public async Task<ProjectConversationSourceEmailView?> ReadSourceEmailAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken = default)
    {
        ProjectConversationSourceEmailView? source = await GetSourceEmailAsync(tenantId, intakeId, cancellationToken).ConfigureAwait(false);
        return source is not null &&
            string.Equals(source.TenantId, tenantId, StringComparison.Ordinal) &&
            string.Equals(source.IntakeId, intakeId, StringComparison.Ordinal)
            ? source
            : null;
    }

    public async Task UpsertSourceEmailAsync(ProjectConversationSourceEmailView source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();

        string sourceKey = ProjectConversationSourceEmailView.KeyFor(source.TenantId, source.IntakeId);
        bool sourceUpdated = false;
        _ = _sourceEmails.AddOrUpdate(
            sourceKey,
            (_, incoming) =>
            {
                sourceUpdated = true;
                return incoming;
            },
            (_, existing, incoming) =>
            {
                if (!ProjectConversationSourceEmailView.ShouldReplace(existing, incoming) || existing == incoming)
                {
                    sourceUpdated = false;
                    return existing;
                }

                sourceUpdated = true;
                return incoming;
            },
            source);
        if (!sourceUpdated)
        {
            return;
        }

        bool materialized = false;
        if (_itemsByIntake.TryGetValue(IntakeIndexKeyFor(source.TenantId, source.IntakeId), out ConcurrentDictionary<string, byte>? itemKeys))
        {
            foreach (string itemKey in itemKeys.Keys)
            {
                _items.AddOrUpdate(
                    itemKey,
                    static (_, _) => throw new InvalidOperationException("Cannot enrich a missing conversation item."),
                    (_, existing, incoming) =>
                    {
                        if (!ProjectConversationItemView.IsSourceEmailEnrichableKind(existing.Kind))
                        {
                            return existing;
                        }

                        ProjectConversationItemView enriched = existing.WithSourceEmail(incoming);
                        if (existing.IsEquivalentTo(enriched))
                        {
                            return existing;
                        }

                        materialized = true;
                        return enriched;
                    },
                    source);
            }
        }

        if (materialized)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(source.TenantId, source.SourceVersion, source.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task UpsertParticipantResolutionAsync(ParticipantResolutionView participant, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(participant);
        cancellationToken.ThrowIfCancellationRequested();

        string participantKey = ParticipantResolutionView.KeyFor(participant.TenantId, participant.ResolutionId, participant.SourceParticipantId);
        _participants.AddOrUpdate(
            participantKey,
            static (_, incoming) => incoming,
            static (_, existing, incoming) => incoming.SourceVersion >= existing.SourceVersion ? incoming : existing,
            participant);
        if (!_participants.TryGetValue(participantKey, out ParticipantResolutionView? effective) ||
            !Equals(effective, participant))
        {
            return;
        }

        string intakeKey = IntakeIndexKeyFor(participant.TenantId, participant.IntakeId);
        _ = _participantsByIntake
            .GetOrAdd(intakeKey, static _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))
            .TryAdd(participantKey, 0);

        bool materialized = false;
        if (_itemsByIntake.TryGetValue(intakeKey, out ConcurrentDictionary<string, byte>? itemKeys))
        {
            foreach (string itemKey in itemKeys.Keys)
            {
                if (_items.TryGetValue(itemKey, out ProjectConversationItemView? association) &&
                    ProjectConversationItemView.IsAssociationContextKind(association.Kind))
                {
                    materialized |= UpsertMaterializedParticipant(participant, association);
                }
            }
        }

        if (materialized)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(participant.TenantId, participant.SourceVersion, participant.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task UpsertAttachmentReferencesAsync(ProjectConversationAttachmentSetView attachments, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        cancellationToken.ThrowIfCancellationRequested();

        string attachmentKey = ProjectConversationAttachmentSetView.KeyFor(attachments.TenantId, attachments.IntakeId);
        _attachments.AddOrUpdate(
            attachmentKey,
            static (_, incoming) => incoming,
            static (_, existing, incoming) => ProjectConversationAttachmentSetView.ShouldReplace(existing, incoming) ? incoming : existing,
            attachments);
        if (!_attachments.TryGetValue(attachmentKey, out ProjectConversationAttachmentSetView? effective) ||
            !Equals(effective, attachments))
        {
            return;
        }

        string intakeKey = IntakeIndexKeyFor(attachments.TenantId, attachments.IntakeId);
        _ = _attachmentsByIntake
            .GetOrAdd(intakeKey, static _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))
            .TryAdd(attachmentKey, 0);

        bool materialized = false;
        if (_itemsByIntake.TryGetValue(intakeKey, out ConcurrentDictionary<string, byte>? itemKeys))
        {
            foreach (string itemKey in itemKeys.Keys)
            {
                if (_items.TryGetValue(itemKey, out ProjectConversationItemView? association) &&
                    ProjectConversationItemView.IsAssociationContextKind(association.Kind))
                {
                    materialized |= UpsertMaterializedAttachments(attachments, association);
                }
            }
        }

        if (materialized)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(attachments.TenantId, attachments.SourceVersion, attachments.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public Task<IReadOnlyList<ProjectConversationAttachmentStorageCandidate>> GetAttachmentStorageCandidatesAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(intakeId);
        cancellationToken.ThrowIfCancellationRequested();

        string intakeKey = IntakeIndexKeyFor(tenantId, intakeId);
        if (!_attachments.TryGetValue(ProjectConversationAttachmentSetView.KeyFor(tenantId, intakeId), out ProjectConversationAttachmentSetView? attachmentSet) ||
            !_itemsByIntake.TryGetValue(intakeKey, out ConcurrentDictionary<string, byte>? itemKeys))
        {
            return Task.FromResult<IReadOnlyList<ProjectConversationAttachmentStorageCandidate>>([]);
        }

        ProjectConversationItemView[] associations = itemKeys.Keys
            .Select(key => _items.TryGetValue(key, out ProjectConversationItemView? item) ? item : null)
            .OfType<ProjectConversationItemView>()
            .Where(IsAttachmentStorageAssociationEligible)
            .ToArray();

        ProjectConversationAttachmentStorageCandidate[] candidates = associations
            .SelectMany(association => attachmentSet.Attachments
                .Where(attachment => attachment.IsForOwner(association.ProjectId, association.AssociationId) &&
                    attachment.StorageStatus is ProjectConversationAttachmentStatus.Pending or ProjectConversationAttachmentStatus.Retryable)
                .Select(attachment => new ProjectConversationAttachmentStorageCandidate(
                    tenantId,
                    association.ProjectId,
                    association.AssociationId,
                    intakeId,
                    association.SourceMailboxId,
                    association.SourceProviderMessageId ?? attachment.IntakeId,
                    attachment.ProviderAttachmentId,
                    attachment.Ordinal,
                    attachment.SafeDisplayName,
                    attachment.ContentType,
                    attachment.SizeInBytes,
                    attachment.StorageStatus,
                    attachment.FolderId,
                    attachment.FileId,
                    attachment.RedactionState,
                    Math.Max(association.SourceVersion, attachment.SourceVersion),
                    string.IsNullOrWhiteSpace(association.CorrelationId) ? attachment.CorrelationId : association.CorrelationId, attachment.RetryState, attachment)))
            .ToArray();

        return Task.FromResult<IReadOnlyList<ProjectConversationAttachmentStorageCandidate>>(candidates);
    }

    public Task<ProjectConversationIngestionSource?> GetIngestionSourceAsync(
        string tenantId,
        string projectId,
        string associationId,
        string intakeId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(associationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(intakeId);
        cancellationToken.ThrowIfCancellationRequested();

        string intakeKey = IntakeIndexKeyFor(tenantId, intakeId);
        ProjectConversationItemView? association = _itemsByIntake.TryGetValue(intakeKey, out ConcurrentDictionary<string, byte>? itemKeys)
            ? itemKeys.Keys
                .Select(key => _items.TryGetValue(key, out ProjectConversationItemView? item) ? item : null)
                .OfType<ProjectConversationItemView>()
                .SingleOrDefault(item =>
                    ProjectConversationItemView.IsAssociationContextKind(item.Kind)
                    && string.Equals(item.ProjectId, projectId, StringComparison.Ordinal)
                    && string.Equals(item.AssociationId, associationId, StringComparison.Ordinal))
            : null;
        if (association is null)
        {
            return Task.FromResult<ProjectConversationIngestionSource?>(null);
        }

        _items.TryGetValue(
            ProjectConversationItemView.KeyFor(tenantId, projectId, ProjectConversationItemView.DecisionItemIdFor(associationId, association.SourceVersion)),
            out ProjectConversationItemView? pairedDecision);
        if (ProjectConversationItemView.IsSupersededPriorProject(association, projectId, pairedDecision)
            || !_sourceEmails.TryGetValue(ProjectConversationSourceEmailView.KeyFor(tenantId, intakeId), out ProjectConversationSourceEmailView? source)
            || !_attachments.TryGetValue(ProjectConversationAttachmentSetView.KeyFor(tenantId, intakeId), out ProjectConversationAttachmentSetView? attachmentSet))
        {
            return Task.FromResult<ProjectConversationIngestionSource?>(null);
        }

        ProjectConversationIngestionAttachment[] attachments =
        [.. attachmentSet.Attachments
            .OrderBy(static attachment => attachment.Ordinal)
            .Select(static attachment => new ProjectConversationIngestionAttachment(
                attachment.ProviderAttachmentId,
                attachment.Ordinal + 1,
                attachment.ContentType))];
        return Task.FromResult<ProjectConversationIngestionSource?>(new(
            tenantId,
            projectId,
            associationId,
            intakeId,
            source.SourceMailboxId,
            source.SourceProviderMessageId,
            attachments,
            Math.Max(association.SourceVersion, source.SourceVersion),
            association.CorrelationId));
    }

    public async Task<bool> UpsertAttachmentStorageOutcomeAsync(
        ProjectConversationAttachmentStorageOutcomeView outcome,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        cancellationToken.ThrowIfCancellationRequested();

        string attachmentKey = ProjectConversationAttachmentSetView.KeyFor(outcome.TenantId, outcome.IntakeId);
        ProjectConversationAttachmentSetView updated;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_attachments.TryGetValue(attachmentKey, out var existing)) { return false; }
            updated = existing.Apply(attachment => attachment.WithStorageOutcome(outcome), outcome.SourceVersion, outcome.CorrelationId);
            if (ReferenceEquals(existing, updated)) { return false; }
            if (_attachments.TryUpdate(attachmentKey, updated, existing)) { break; }
        }

        bool materialized = false;
        string intakeKey = IntakeIndexKeyFor(outcome.TenantId, outcome.IntakeId);
        if (_itemsByIntake.TryGetValue(intakeKey, out ConcurrentDictionary<string, byte>? itemKeys))
        {
            foreach (string itemKey in itemKeys.Keys)
            {
                if (_items.TryGetValue(itemKey, out ProjectConversationItemView? association) &&
                    ProjectConversationItemView.IsAssociationContextKind(association.Kind) &&
                    string.Equals(association.AssociationId, outcome.AssociationId, StringComparison.Ordinal))
                {
                    materialized |= UpsertMaterializedAttachments(updated, association);
                }
            }
        }

        if (materialized)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(outcome.TenantId, outcome.SourceVersion, outcome.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }

        return true;
    }

    public async Task UpsertAttachmentSafetyOutcomeAsync(
        ProjectConversationAttachmentSafetyOutcomeView outcome,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        cancellationToken.ThrowIfCancellationRequested();

        string attachmentKey = ProjectConversationAttachmentSetView.KeyFor(outcome.TenantId, outcome.IntakeId);
        ProjectConversationAttachmentSetView updated;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_attachments.TryGetValue(attachmentKey, out var existing)) { return; }
            updated = existing.Apply(attachment => attachment.WithSafetyOutcome(outcome), outcome.SourceVersion, outcome.CorrelationId);
            if (ReferenceEquals(existing, updated)) { return; }
            if (_attachments.TryUpdate(attachmentKey, updated, existing)) { break; }
        }

        bool materialized = false;
        string intakeKey = IntakeIndexKeyFor(outcome.TenantId, outcome.IntakeId);
        if (_itemsByIntake.TryGetValue(intakeKey, out ConcurrentDictionary<string, byte>? itemKeys))
        {
            foreach (string itemKey in itemKeys.Keys)
            {
                if (_items.TryGetValue(itemKey, out ProjectConversationItemView? association) &&
                    ProjectConversationItemView.IsAssociationContextKind(association.Kind) &&
                    string.Equals(association.AssociationId, outcome.AssociationId, StringComparison.Ordinal))
                {
                    materialized |= UpsertMaterializedAttachments(updated, association);
                }
            }
        }

        if (materialized)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(outcome.TenantId, outcome.SourceVersion, outcome.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task UpsertApprovalEventAsync(ApprovalEventView approval, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approval);
        cancellationToken.ThrowIfCancellationRequested();

        string approvalKey = ApprovalEventView.KeyFor(approval.TenantId, approval.ProjectId, approval.ApprovalId);
        if (approval.EventKind is ApprovalEventKind.Request)
        {
            _approvalRequests.AddOrUpdate(
                approvalKey,
                static (_, incoming) => incoming,
                static (_, existing, incoming) => incoming.SourceVersion >= existing.SourceVersion ? incoming : existing,
                approval);
        }

        if (_approvalRequests.TryGetValue(approvalKey, out ApprovalEventView? request))
        {
            approval = approval.WithRequestContext(request);
        }

        bool written = UpsertMaterializedApprovalEvent(approval, approvalKey);
        if (approval.EventKind is ApprovalEventKind.Request &&
            _approvalItemsByApproval.TryGetValue(approvalKey, out ConcurrentDictionary<string, byte>? itemKeys))
        {
            foreach (string itemKey in itemKeys.Keys)
            {
                if (_approvalEvents.TryGetValue(itemKey, out ApprovalEventView? existing) &&
                    existing.EventKind is not ApprovalEventKind.Request)
                {
                    written |= UpsertMaterializedApprovalEvent(existing.WithRequestContext(approval), approvalKey);
                }
            }
        }

        if (written)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(approval.TenantId, approval.SourceVersion, approval.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task UpsertFailureStateEventAsync(FailureStateEventView failure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(failure);
        cancellationToken.ThrowIfCancellationRequested();

        bool written = UpsertMaterializedFailureStateEvent(failure);
        if (written)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(failure.TenantId, failure.SourceVersion, failure.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task UpsertAiOutcomeEventAsync(AiOutcomeEventView outcome, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        cancellationToken.ThrowIfCancellationRequested();

        bool written = UpsertMaterializedAiOutcomeEvent(outcome);
        if (!written)
        {
            return;
        }

        // Story 10.6b transport (reuse path): when a server-verified AI response progress row is materialized — the
        // producer's rendering/completed/failed/unavailable states or the cancellation path's stopped state — publish a
        // metadata-only "project-conversation changed" signal so subscribed UI clients re-query the typed read state and
        // render the new partial/terminal progress. Non-progress outcomes publish only the bounded detail signal.
        if (!string.IsNullOrWhiteSpace(outcome.AiResponseProgressState))
        {
            await _changePublisher.PublishProjectConversationChangedAsync(outcome.TenantId, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(outcome.TenantId, outcome.SourceVersion, outcome.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task UpsertTaskIntentAsync(TaskIntentRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        cancellationToken.ThrowIfCancellationRequested();

        string taskIntentKey = ProjectConversationKeySegment.TaskIntentKey(record.TenantId, record.ProjectId, record.TaskIntentId);
        _taskIntents.AddOrUpdate(
            taskIntentKey,
            static (_, incoming) => incoming,
            static (_, existing, incoming) => ShouldReplaceTaskIntent(existing, incoming) ? incoming : existing,
            record);
        if (!_taskIntents.TryGetValue(taskIntentKey, out TaskIntentRecord? effective) ||
            !Equals(effective, record))
        {
            return;
        }

        bool materialized = false;
        string prefix = ProjectConversationKeySegment.ProjectItemPrefix(record.TenantId, record.ProjectId);
        foreach (string itemKey in _items.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
        {
            _items.AddOrUpdate(
                itemKey,
                static (_, _) => throw new InvalidOperationException("Cannot materialize task intent for a missing conversation item."),
                (_, existing, incoming) =>
                {
                    if (!ShouldAttachTaskIntent(existing, incoming))
                    {
                        return existing;
                    }

                    materialized = true;
                    return existing.WithTaskIntent(incoming);
                },
                record);
        }

        if (materialized)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(record.TenantId, record.SourceVersion, record.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task UpsertTaskIntentMarkerAsync(TaskIntentMarkerView marker, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(marker);
        cancellationToken.ThrowIfCancellationRequested();

        if (!marker.IsWellFormed())
        {
            return;
        }

        TaskIntentMarkerView sanitized = marker.StripExcerptTokens();
        bool materialized = false;
        string prefix = ProjectConversationKeySegment.ProjectItemPrefix(sanitized.TenantId, sanitized.ProjectId);
        foreach (string itemKey in _items.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
        {
            _items.AddOrUpdate(
                itemKey,
                static (_, _) => throw new InvalidOperationException("Cannot materialize task intent marker for a missing conversation item."),
                (_, existing, incoming) =>
                {
                    if (!ShouldAttachIntentMarker(existing, incoming))
                    {
                        return existing;
                    }

                    ProjectConversationItemView updated = existing.WithIntentMarker(incoming);
                    if (!ReferenceEquals(updated, existing))
                    {
                        materialized = true;
                    }

                    return updated;
                },
                sanitized);
        }

        if (materialized)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(sanitized.TenantId, sanitized.SourceVersion, sanitized.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public Task UpsertAiActionProposalAsync(
        string tenantId,
        AiActionProposalRecord proposal,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(proposal);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(proposal.AssociationId) ||
            proposal.EvidenceSnapshotSourceVersion is null)
        {
            return Task.CompletedTask;
        }

        _aiActionProposals[ProposalStateKeyFor(tenantId, proposal.ProposalId)] = proposal;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AiActionProposalRecord>> ReadAiActionProposalsForAssociationAsync(
        string tenantId,
        string associationId,
        long correctedSourceVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(associationId);
        cancellationToken.ThrowIfCancellationRequested();

        string proposalPrefix = $"{ProjectConversationKeySegment.Encode(tenantId)}:proposal:";
        IReadOnlyList<AiActionProposalRecord> proposals = _aiActionProposals
            .Where(item => item.Key.StartsWith(proposalPrefix, StringComparison.Ordinal) &&
                string.Equals(item.Value.AssociationId, associationId, StringComparison.Ordinal) &&
                item.Value.EvidenceSnapshotSourceVersion is > 0 &&
                item.Value.EvidenceSnapshotSourceVersion <= correctedSourceVersion)
            .Select(static item => item.Value)
            .OrderBy(static proposal => proposal.ProposalId, StringComparer.Ordinal)
            .ToArray();
        return Task.FromResult(proposals);
    }

    public async Task UpsertProjectConversationMessageAsync(
        ProjectConversationMessageAppended message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        ProjectConversationItemView item = ProjectConversationItemView.FromUserMessage(message);
        string key = ProjectConversationItemView.KeyFor(item.TenantId, item.ProjectId, item.ItemId);
        bool written = false;
        _ = _items.AddOrUpdate(
            key,
            (_, incoming) =>
            {
                written = true;
                return incoming.WithProjectedAt(null, _clock);
            },
            (_, existing, incoming) =>
            {
                if (!ProjectConversationItemView.ShouldReplace(existing, incoming) || existing.IsEquivalentTo(incoming))
                {
                    written = false;
                    return existing;
                }

                written = true;
                return incoming.WithProjectedAt(existing, _clock);
            },
            item);
        if (written)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(item.TenantId, item.SourceVersion, item.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public Task<TaskIntentRecord?> GetTaskIntentAsync(
        string tenantId,
        string projectId,
        string taskIntentId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string taskIntentKey = ProjectConversationKeySegment.TaskIntentKey(tenantId, projectId, taskIntentId);
        return Task.FromResult(
            _taskIntents.TryGetValue(taskIntentKey, out TaskIntentRecord? record) &&
            string.Equals(record.TenantId, tenantId, StringComparison.Ordinal) &&
            string.Equals(record.ProjectId, projectId, StringComparison.Ordinal)
                ? record
                : null);
    }

    public Task<ProjectConversationPage> ReadPageAsync(
        string tenantId,
        string projectId,
        ProjectConversationCursorPosition? cursorPosition,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, 100);
        cancellationToken.ThrowIfCancellationRequested();

        string prefix = ProjectConversationKeySegment.ProjectItemPrefix(tenantId, projectId);
        ProjectConversationItemView[] ordered = _items
            .Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(static pair => pair.Value)
            .Where(item =>
                string.Equals(item.TenantId, tenantId, StringComparison.Ordinal) &&
                string.Equals(item.ProjectId, projectId, StringComparison.Ordinal))
            .OrderByDescending(static item => item.OccurredAt)
            .ThenByDescending(static item => item.ItemId, StringComparer.Ordinal)
            .ToArray();
        ProjectConversationItemView? latest = ProjectConversationItemView.LatestOf(ordered);
        ProjectConversationItemView[] pageItems = ordered
            .Where(item => cursorPosition is null || IsBeforeCursor(item, cursorPosition.OccurredAt, cursorPosition.ItemId))
            .Take(pageSize + 1)
            .ToArray();
        bool hasMore = pageItems.Length > pageSize;
        ProjectConversationItemView[] visible = pageItems.Take(pageSize).ToArray();
        ProjectConversationCursorPosition? nextCursorPosition = hasMore && visible.Length > 0
            ? new ProjectConversationCursorPosition(visible[^1].OccurredAt, visible[^1].ItemId)
            : null;
        return Task.FromResult(new ProjectConversationPage(visible, nextCursorPosition, hasMore, pageSize, latest, ordered));
    }

    public Task<IReadOnlyList<ProjectConversationItemView>> ReadAiContextPackageItemsAsync(
        string tenantId,
        string projectId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string prefix = ProjectConversationKeySegment.ProjectItemPrefix(tenantId, projectId);
        ProjectConversationItemView[] items = _items
            .Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(static pair => pair.Value)
            .Where(item =>
                string.Equals(item.TenantId, tenantId, StringComparison.Ordinal) &&
                string.Equals(item.ProjectId, projectId, StringComparison.Ordinal))
            .OrderBy(static item => item.OccurredAt)
            .ThenBy(static item => item.ItemId, StringComparer.Ordinal)
            .ToArray();
        return Task.FromResult<IReadOnlyList<ProjectConversationItemView>>(ProjectConversationItemView.CurrentContextRows(items));
    }

    public Task<IReadOnlyList<string>> EnumerateTenantIdsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] tenants = _items.Values
            .Select(static item => item.TenantId)
            .Concat(_approvalEvents.Values.Select(static approval => approval.TenantId))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        return Task.FromResult<IReadOnlyList<string>>(tenants);
    }

    public Task<IReadOnlyList<AdminQueueSummaryProjectionItem>> ReadOperationalQueueItemsAsync(
        string tenantId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        cancellationToken.ThrowIfCancellationRequested();

        FixedClock clock = new(nowUtc);
        IEnumerable<ApprovalEventView> approvals = _approvalEvents.Values
            .Where(approval => string.Equals(approval.TenantId, tenantId, StringComparison.Ordinal));
        return Task.FromResult(ApprovalQueueItemBuilder.BuildPending(approvals, clock));
    }

    public Task<IReadOnlyList<ApprovalEventView>> ReadApprovalEventsAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        cancellationToken.ThrowIfCancellationRequested();

        ApprovalEventView[] approvals = _approvalEvents.Values
            .Where(approval => string.Equals(approval.TenantId, tenantId, StringComparison.Ordinal))
            .OrderBy(static approval => approval.ProjectId, StringComparer.Ordinal)
            .ThenBy(static approval => approval.ApprovalId, StringComparer.Ordinal)
            .ThenBy(static approval => approval.SourceVersion)
            .ToArray();
        return Task.FromResult<IReadOnlyList<ApprovalEventView>>(approvals);
    }

    private sealed class FixedClock(DateTimeOffset now) : ISystemClock
    {
        public DateTimeOffset UtcNow { get; } = now.ToUniversalTime();
    }

    private static bool IsBeforeCursor(ProjectConversationItemView item, DateTimeOffset cursorTime, string? cursorItemId)
        => cursorItemId is null ||
            item.OccurredAt < cursorTime ||
            (item.OccurredAt == cursorTime && string.CompareOrdinal(item.ItemId, cursorItemId) < 0);

    private static bool ShouldAttachTaskIntent(ProjectConversationItemView item, TaskIntentRecord record)
        => string.Equals(item.TenantId, record.TenantId, StringComparison.Ordinal) &&
            string.Equals(item.ProjectId, record.ProjectId, StringComparison.Ordinal) &&
            (string.Equals(item.ItemId, record.SourceMessageId, StringComparison.Ordinal) ||
                string.Equals(item.SourceProviderMessageId, record.SourceMessageId, StringComparison.Ordinal) ||
                string.Equals(item.AssociationId, record.SourceMessageId, StringComparison.Ordinal)) &&
            (item.CapturedTaskIntent is null || ShouldReplaceTaskIntent(item.CapturedTaskIntent, record));

    private static bool ShouldAttachIntentMarker(ProjectConversationItemView item, TaskIntentMarkerView marker)
        => item.Kind == ProjectConversationItemKind.EmailDerived &&
            string.Equals(item.TenantId, marker.TenantId, StringComparison.Ordinal) &&
            string.Equals(item.ProjectId, marker.ProjectId, StringComparison.Ordinal) &&
            (string.Equals(item.ItemId, marker.SourceMessageId, StringComparison.Ordinal) ||
                string.Equals(item.SourceProviderMessageId, marker.SourceMessageId, StringComparison.Ordinal) ||
                string.Equals(item.IntakeId, marker.SourceMessageId, StringComparison.Ordinal) ||
                string.Equals(item.AssociationId, marker.SourceMessageId, StringComparison.Ordinal)) &&
            (item.IntentMarker is null || ProjectConversationItemView.ShouldReplaceIntentMarker(item.IntentMarker, marker));

    private static bool ShouldReplaceTaskIntent(TaskIntentRecord existing, TaskIntentRecord incoming)
        => incoming.SourceVersion > existing.SourceVersion ||
            incoming.SourceVersion == existing.SourceVersion &&
            TaskIntentStateRank(incoming.State) >= TaskIntentStateRank(existing.State);

    private static int TaskIntentStateRank(TaskIntentState state)
        => state switch
        {
            TaskIntentState.Captured => 0,
            TaskIntentState.Blocked or TaskIntentState.Rejected => 1,
            TaskIntentState.Converted or
                TaskIntentState.NotActionable or
                TaskIntentState.Duplicate or
                TaskIntentState.AlreadyHandled or
                TaskIntentState.OutOfScope => 2,
            _ => 0,
        };

    private static string IntakeIndexKeyFor(string tenantId, string intakeId)
        => $"{ProjectConversationKeySegment.Encode(tenantId)}:project-conversation:{ProjectConversationKeySegment.EncodeIntakeId(intakeId)}:items";

    private static string ProposalStateKeyFor(string tenantId, string proposalId)
        => $"{ProjectConversationKeySegment.Encode(tenantId)}:proposal:{ProjectConversationKeySegment.Encode(proposalId)}";

    private static bool IsAttachmentStorageAssociationEligible(ProjectConversationItemView item)
        => ProjectConversationItemView.IsAssociationContextKind(item.Kind) &&
            item.LifecycleState is LifecycleState.Associated or LifecycleState.Corrected &&
            !ProjectConversationItemView.IsSupersededPriorProject(item, item.ProjectId, null) &&
            string.IsNullOrWhiteSpace(item.SupersededByAssociationId) &&
            item.IsCorrectedContextStale is not true;

    private bool UpsertMaterializedParticipant(ParticipantResolutionView participant, ProjectConversationItemView association)
    {
        ProjectConversationItemView item = ProjectConversationItemView.FromParticipant(participant, association);
        string key = ProjectConversationItemView.KeyFor(item.TenantId, item.ProjectId, item.ItemId);
        bool written = false;
        _ = _items.AddOrUpdate(
            key,
            (_, incoming) =>
            {
                written = true;
                return incoming.WithProjectedAt(null, _clock);
            },
            (_, existing, incoming) =>
            {
                if (!ProjectConversationItemView.ShouldReplace(existing, incoming) || existing.IsEquivalentTo(incoming))
                {
                    written = false;
                    return existing;
                }

                written = true;
                return incoming.WithProjectedAt(existing, _clock);
            },
            item);
        if (!written)
        {
            return false;
        }

        _ = _itemsByIntake
            .GetOrAdd(IntakeIndexKeyFor(item.TenantId, item.IntakeId), static _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))
            .TryAdd(key, 0);
        return true;
    }

    private bool UpsertMaterializedAttachments(ProjectConversationAttachmentSetView attachmentSet, ProjectConversationItemView association)
    {
        bool anyWritten = false;
        foreach (ProjectConversationAttachmentReferenceView attachment in attachmentSet.Attachments)
        {
            ProjectConversationItemView item = ProjectConversationItemView.FromAttachment(attachment, association);
            string key = ProjectConversationItemView.KeyFor(item.TenantId, item.ProjectId, item.ItemId);
            bool written = false;
            _ = _items.AddOrUpdate(
                key,
                (_, incoming) =>
                {
                    written = true;
                    return incoming.WithProjectedAt(null, _clock);
                },
                (_, existing, incoming) =>
                {
                    if (!ProjectConversationItemView.ShouldReplace(existing, incoming))
                    {
                        written = false;
                        return existing;
                    }

                    written = true;
                    return incoming.PreserveReviews(existing).WithProjectedAt(existing, _clock);
                },
                item);
            if (!written)
            {
                continue;
            }

            _ = _itemsByIntake
                .GetOrAdd(IntakeIndexKeyFor(item.TenantId, item.IntakeId), static _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))
                .TryAdd(key, 0);
            anyWritten = true;
        }

        return anyWritten;
    }

    private bool UpsertMaterializedApprovalEvent(ApprovalEventView approval, string approvalKey)
    {
        string eventKey = ProjectConversationItemView.KeyFor(approval.TenantId, approval.ProjectId, approval.StableItemId);
        _approvalEvents.AddOrUpdate(
            eventKey,
            static (_, incoming) => incoming,
            static (_, existing, incoming) => incoming.SourceVersion >= existing.SourceVersion ? incoming : existing,
            approval);
        if (!_approvalEvents.TryGetValue(eventKey, out ApprovalEventView? effective) ||
            !Equals(effective, approval))
        {
            return false;
        }

        ProjectConversationItemView item = ProjectConversationItemView.FromApprovalEvent(approval);
        bool written = false;
        _ = _items.AddOrUpdate(
            eventKey,
            (_, incoming) =>
            {
                written = true;
                return incoming.WithProjectedAt(null, _clock);
            },
            (_, existing, incoming) =>
            {
                if (!ProjectConversationItemView.ShouldReplace(existing, incoming))
                {
                    written = false;
                    return existing;
                }

                ProjectConversationItemView candidate = incoming.WithProjectedAt(existing, _clock);
                if (Equals(existing, candidate))
                {
                    written = false;
                    return existing;
                }

                written = true;
                return candidate;
            },
            item);
        if (!written)
        {
            return false;
        }

        _ = _approvalItemsByApproval
            .GetOrAdd(approvalKey, static _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))
            .TryAdd(eventKey, 0);
        return true;
    }

    private bool UpsertMaterializedFailureStateEvent(FailureStateEventView failure)
    {
        string eventKey = FailureStateEventView.KeyFor(failure.TenantId, failure.ProjectId, failure.StableItemId);
        _failureEvents.AddOrUpdate(
            eventKey,
            static (_, incoming) => incoming,
            static (_, existing, incoming) => incoming.SourceVersion >= existing.SourceVersion ? incoming : existing,
            failure);
        if (!_failureEvents.TryGetValue(eventKey, out FailureStateEventView? effective) ||
            !Equals(effective, failure))
        {
            return false;
        }

        ProjectConversationItemView item = ProjectConversationItemView.FromFailureStateEvent(failure);
        bool written = false;
        _ = _items.AddOrUpdate(
            eventKey,
            (_, incoming) =>
            {
                written = true;
                return incoming.WithProjectedAt(null, _clock);
            },
            (_, existing, incoming) =>
            {
                if (!ProjectConversationItemView.ShouldReplace(existing, incoming))
                {
                    written = false;
                    return existing;
                }

                ProjectConversationItemView candidate = incoming.WithProjectedAt(existing, _clock);
                if (Equals(existing, candidate))
                {
                    written = false;
                    return existing;
                }

                written = true;
                return candidate;
            },
            item);
        if (!written)
        {
            return false;
        }

        _ = _itemsByIntake
            .GetOrAdd(IntakeIndexKeyFor(item.TenantId, item.IntakeId), static _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))
            .TryAdd(eventKey, 0);
        return true;
    }

    private bool UpsertMaterializedAiOutcomeEvent(AiOutcomeEventView outcome)
    {
        string eventKey = ProjectConversationItemView.KeyFor(outcome.TenantId, outcome.ProjectId, outcome.StableItemId);
        _aiOutcomeEvents.AddOrUpdate(
            eventKey,
            static (_, incoming) => incoming,
            static (_, existing, incoming) => incoming.SourceVersion >= existing.SourceVersion ? incoming : existing,
            outcome);
        if (!_aiOutcomeEvents.TryGetValue(eventKey, out AiOutcomeEventView? effective) ||
            !Equals(effective, outcome))
        {
            return false;
        }

        ProjectConversationItemView item = ProjectConversationItemView.FromAiOutcomeEvent(outcome);
        bool written = false;
        _ = _items.AddOrUpdate(
            eventKey,
            (_, incoming) =>
            {
                written = true;
                return incoming.WithPreservedStartedSourceVersion(null).WithProjectedAt(null, _clock);
            },
            (_, existing, incoming) =>
            {
                if (!ProjectConversationItemView.ShouldReplace(existing, incoming))
                {
                    written = false;
                    return existing;
                }

                ProjectConversationItemView candidate = incoming.WithPreservedStartedSourceVersion(existing).WithProjectedAt(existing, _clock);
                if (Equals(existing, candidate))
                {
                    written = false;
                    return existing;
                }

                written = true;
                return candidate;
            },
            item);
        if (!written)
        {
            return false;
        }

        _ = _itemsByIntake
            .GetOrAdd(IntakeIndexKeyFor(item.TenantId, item.IntakeId), static _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))
            .TryAdd(eventKey, 0);
        return true;
    }
}
