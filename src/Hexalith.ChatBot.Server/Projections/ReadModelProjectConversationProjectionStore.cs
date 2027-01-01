using Hexalith.ChatBot.Server.Governance.Conversations;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.EventStore.Client.Projections;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed class ReadModelProjectConversationProjectionStore(
    IReadModelStore store,
    IProjectConversationChangePublisher? changePublisher = null,
    ISystemClock? clock = null) : IProjectConversationProjectionStore
{
    private const string ProjectionType = nameof(ReadModelProjectConversationProjectionStore);
    private readonly IProjectConversationChangePublisher _changePublisher =
        changePublisher ?? NoOpProjectConversationChangePublisher.Instance;

    /// <summary>Gets the intake-owned root keys without including shared project or tenant indexes.</summary>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <param name="intakeId">The intake identifier.</param>
    /// <returns>The existing production root keys, with discovery indexes last.</returns>
    internal static IReadOnlyList<string> IntakeReadModelKeysFor(string tenantId, string intakeId)
        =>
        [
            ProjectConversationSourceEmailView.KeyFor(tenantId, intakeId),
            ProjectConversationAttachmentSetView.KeyFor(tenantId, intakeId),
            AttachmentIndexKeyFor(tenantId, intakeId),
            ParticipantIndexKeyFor(tenantId, intakeId),
            IntakeIndexKeyFor(tenantId, intakeId),
        ];

    /// <summary>Inventories indexed intake-owned rows for isolated recovery-fixture cleanup.</summary>
    /// <remarks>
    /// Capture before erasing discovery indexes. Shared indexes are read but never returned for erasure.
    /// Key-addressed reads cannot discover arbitrary unindexed orphans or fence concurrent projection writers.
    /// </remarks>
    /// <param name="tenantId">The fixture tenant identifier.</param>
    /// <param name="intakeId">The fixture intake identifier.</param>
    /// <param name="cancellationToken">Cancels inventory reads.</param>
    /// <returns>Descendant keys followed by the intake roots.</returns>
    internal async Task<IReadOnlyList<string>> GetIntakeReadModelKeysAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> roots = IntakeReadModelKeysFor(tenantId, intakeId);
        HashSet<string> descendants = new(StringComparer.Ordinal);
        ProjectConversationParticipantIndex participants = await GetParticipantIndexAsync(
            tenantId, intakeId, cancellationToken).ConfigureAwait(false);
        foreach (string key in participants.ParticipantKeys)
        {
            ParticipantResolutionView? participant = await GetAsync<ParticipantResolutionView>(key, cancellationToken)
                .ConfigureAwait(false);
            if (participant is not null)
            {
                if (!string.Equals(participant.TenantId, tenantId, StringComparison.Ordinal) ||
                    !string.Equals(participant.IntakeId, intakeId, StringComparison.Ordinal) ||
                    !string.Equals(key, ParticipantResolutionView.KeyFor(
                        tenantId, participant.ResolutionId, participant.SourceParticipantId), StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The intake participant index references a foreign read model.");
                }

                descendants.Add(key);
            }
        }

        ProjectConversationIntakeIndex intake = await GetIntakeIndexAsync(tenantId, intakeId, cancellationToken)
            .ConfigureAwait(false);
        ProjectConversationTenantProjectIndex projects = await GetTenantProjectIndexAsync(tenantId, cancellationToken)
            .ConfigureAwait(false);
        foreach (string projectId in projects.ProjectIds.Concat(intake.Items.Select(static item => item.ProjectId))
            .Distinct(StringComparer.Ordinal))
        {
            ProjectConversationIndex project = await GetIndexAsync(tenantId, projectId, cancellationToken)
                .ConfigureAwait(false);
            foreach (string itemId in project.ItemIds.Concat(intake.Items
                .Where(item => string.Equals(item.ProjectId, projectId, StringComparison.Ordinal))
                .Select(static item => item.ItemId)).Distinct(StringComparer.Ordinal))
            {
                string key = ProjectConversationItemView.KeyFor(tenantId, projectId, itemId);
                ProjectConversationItemView? item = await GetAsync<ProjectConversationItemView>(key, cancellationToken)
                    .ConfigureAwait(false);
                if (item is not null &&
                    string.Equals(item.TenantId, tenantId, StringComparison.Ordinal) &&
                    string.Equals(item.IntakeId, intakeId, StringComparison.Ordinal))
                {
                    descendants.Add(key);
                }
            }
        }

        return [.. descendants.Order(StringComparer.Ordinal), .. roots];
    }

    public async Task UpsertAsync(ProjectConversationItemView item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ProjectConversationSourceEmailView? source = await GetSourceEmailAsync(item.TenantId, item.IntakeId, cancellationToken).ConfigureAwait(false);
        if (source is not null && ProjectConversationItemView.IsSourceEmailEnrichableKind(item.Kind))
        {
            item = item.WithSourceEmail(source);
        }

        string itemKey = ProjectConversationItemView.KeyFor(item.TenantId, item.ProjectId, item.ItemId);
        string indexKey = IndexKeyFor(item.TenantId, item.ProjectId);
        ProjectConversationItemView? existing = await GetAsync<ProjectConversationItemView>(itemKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null && !ProjectConversationItemView.ShouldReplace(existing, item))
        {
            return;
        }

        bool itemUnchanged = existing is not null && existing.IsEquivalentTo(item);
        item = item.PreserveReviews(existing).WithProjectedAt(existing, clock);
        ProjectConversationIndex index = await GetIndexAsync(item.TenantId, item.ProjectId, cancellationToken).ConfigureAwait(false);
        bool inProjectIndex = index.ItemIds.Contains(item.ItemId, StringComparer.Ordinal);
        ProjectConversationIntakeIndex intakeIndex = await GetIntakeIndexAsync(item.TenantId, item.IntakeId, cancellationToken).ConfigureAwait(false);
        ProjectConversationItemRef itemRef = new(item.ProjectId, item.ItemId);
        bool inIntakeIndex = intakeIndex.Items.Contains(itemRef);
        if (itemUnchanged && inProjectIndex && inIntakeIndex)
        {
            return;
        }

        string[] itemIds = inProjectIndex
            ? index.ItemIds.ToArray()
            : index.ItemIds.Concat([item.ItemId]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        await UpsertTenantProjectIndexAsync(item.TenantId, item.ProjectId, cancellationToken).ConfigureAwait(false);
        ProjectConversationItemRef[] itemRefs = inIntakeIndex
            ? intakeIndex.Items.ToArray()
            : intakeIndex.Items
                .Concat([itemRef])
                .Distinct()
                .OrderBy(static entry => entry.ProjectId, StringComparer.Ordinal)
                .ThenBy(static entry => entry.ItemId, StringComparer.Ordinal)
                .ToArray();

        if (!itemUnchanged)
        {
            await SaveAsync(itemKey, item, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!inProjectIndex)
        {
            await SaveAsync(indexKey, new ProjectConversationIndex(item.TenantId, item.ProjectId, itemIds), cancellationToken).ConfigureAwait(false);
        }

        if (!inIntakeIndex)
        {
            await SaveAsync(IntakeIndexKeyFor(item.TenantId, item.IntakeId), new ProjectConversationIntakeIndex(item.TenantId, item.IntakeId, itemRefs), cancellationToken).ConfigureAwait(false);
        }

        if (ProjectConversationItemView.IsAssociationContextKind(item.Kind))
        {
            await MaterializeParticipantsForAssociationAsync(item, cancellationToken).ConfigureAwait(false);
            await MaterializeAttachmentsForAssociationAsync(item, cancellationToken).ConfigureAwait(false);
        }

        await _changePublisher
            .PublishProjectConversationProjectionChangedAsync(item.TenantId, item.SourceVersion, item.CorrelationId, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ProjectConversationSourceEmailView?> GetSourceEmailAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken = default)
        => await GetAsync<ProjectConversationSourceEmailView>(ProjectConversationSourceEmailView.KeyFor(tenantId, intakeId), cancellationToken).ConfigureAwait(false);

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
        string sourceKey = ProjectConversationSourceEmailView.KeyFor(source.TenantId, source.IntakeId);
        ProjectConversationSourceEmailView? existing = await GetSourceEmailAsync(source.TenantId, source.IntakeId, cancellationToken).ConfigureAwait(false);
        if (existing is not null && !ProjectConversationSourceEmailView.ShouldReplace(existing, source))
        {
            return;
        }

        if (existing is null || existing != source)
        {
            await SaveAsync(sourceKey, source, cancellationToken)
                .ConfigureAwait(false);
        }

        ProjectConversationIntakeIndex intakeIndex = await GetIntakeIndexAsync(source.TenantId, source.IntakeId, cancellationToken).ConfigureAwait(false);
        bool materialized = false;
        foreach (ProjectConversationItemRef itemRef in intakeIndex.Items)
        {
            string itemKey = ProjectConversationItemView.KeyFor(source.TenantId, itemRef.ProjectId, itemRef.ItemId);
            ProjectConversationItemView? item = await GetAsync<ProjectConversationItemView>(itemKey, cancellationToken)
                .ConfigureAwait(false);
            if (item is not null && ProjectConversationItemView.IsSourceEmailEnrichableKind(item.Kind))
            {
                ProjectConversationItemView enriched = item.WithSourceEmail(source);
                if (!item.IsEquivalentTo(enriched))
                {
                    await SaveAsync(itemKey, enriched, cancellationToken)
                        .ConfigureAwait(false);
                    materialized = true;
                }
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
        string participantKey = ParticipantResolutionView.KeyFor(participant.TenantId, participant.ResolutionId, participant.SourceParticipantId);
        ParticipantResolutionView? existing = await GetAsync<ParticipantResolutionView>(participantKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null && existing.SourceVersion > participant.SourceVersion)
        {
            return;
        }

        await SaveAsync(participantKey, participant, cancellationToken)
            .ConfigureAwait(false);

        ProjectConversationParticipantIndex participantIndex = await GetParticipantIndexAsync(participant.TenantId, participant.IntakeId, cancellationToken).ConfigureAwait(false);
        string[] participantKeys = participantIndex.ParticipantKeys
            .Concat([participantKey])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        await SaveAsync(ParticipantIndexKeyFor(participant.TenantId, participant.IntakeId), new ProjectConversationParticipantIndex(participant.TenantId, participant.IntakeId, participantKeys), cancellationToken).ConfigureAwait(false);

        ProjectConversationIntakeIndex intakeIndex = await GetIntakeIndexAsync(participant.TenantId, participant.IntakeId, cancellationToken).ConfigureAwait(false);
        bool materialized = false;
        foreach (ProjectConversationItemRef itemRef in intakeIndex.Items)
        {
            string itemKey = ProjectConversationItemView.KeyFor(participant.TenantId, itemRef.ProjectId, itemRef.ItemId);
            ProjectConversationItemView? association = await GetAsync<ProjectConversationItemView>(itemKey, cancellationToken)
                .ConfigureAwait(false);
            if (association is not null && ProjectConversationItemView.IsAssociationContextKind(association.Kind))
            {
                materialized |= await UpsertMaterializedParticipantAsync(participant, association, cancellationToken).ConfigureAwait(false);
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
        string attachmentKey = ProjectConversationAttachmentSetView.KeyFor(attachments.TenantId, attachments.IntakeId);
        (_, ProjectConversationAttachmentSetView? persisted) = await TryUpdateIfChangedAsync<ProjectConversationAttachmentSetView>(
            attachmentKey,
            current => current is null || ProjectConversationAttachmentSetView.ShouldReplace(current, attachments)
                ? attachments : current,
            cancellationToken).ConfigureAwait(false);
        attachments = persisted ?? attachments;

        ProjectConversationAttachmentIndex attachmentIndex = await GetAttachmentIndexAsync(attachments.TenantId, attachments.IntakeId, cancellationToken).ConfigureAwait(false);
        string[] attachmentKeys = attachmentIndex.AttachmentKeys
            .Concat([attachmentKey])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        await SaveAsync(AttachmentIndexKeyFor(attachments.TenantId, attachments.IntakeId), new ProjectConversationAttachmentIndex(attachments.TenantId, attachments.IntakeId, attachmentKeys), cancellationToken).ConfigureAwait(false);

        ProjectConversationIntakeIndex intakeIndex = await GetIntakeIndexAsync(attachments.TenantId, attachments.IntakeId, cancellationToken).ConfigureAwait(false);
        bool materialized = false;
        foreach (ProjectConversationItemRef itemRef in intakeIndex.Items)
        {
            string itemKey = ProjectConversationItemView.KeyFor(attachments.TenantId, itemRef.ProjectId, itemRef.ItemId);
            ProjectConversationItemView? association = await GetAsync<ProjectConversationItemView>(itemKey, cancellationToken)
                .ConfigureAwait(false);
            if (association is not null && ProjectConversationItemView.IsAssociationContextKind(association.Kind))
            {
                materialized |= await UpsertMaterializedAttachmentsAsync(attachments, association, cancellationToken).ConfigureAwait(false);
            }
        }

        if (materialized)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(attachments.TenantId, attachments.SourceVersion, attachments.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyList<ProjectConversationAttachmentStorageCandidate>> GetAttachmentStorageCandidatesAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(intakeId);

        ProjectConversationAttachmentSetView? attachmentSet = await GetAsync<ProjectConversationAttachmentSetView>(ProjectConversationAttachmentSetView.KeyFor(tenantId, intakeId), cancellationToken).ConfigureAwait(false);
        if (attachmentSet is null)
        {
            return [];
        }

        ProjectConversationIntakeIndex intakeIndex = await GetIntakeIndexAsync(tenantId, intakeId, cancellationToken).ConfigureAwait(false);
        var candidates = new List<ProjectConversationAttachmentStorageCandidate>();
        foreach (ProjectConversationItemRef itemRef in intakeIndex.Items)
        {
            ProjectConversationItemView? association = await GetAsync<ProjectConversationItemView>(ProjectConversationItemView.KeyFor(tenantId, itemRef.ProjectId, itemRef.ItemId), cancellationToken).ConfigureAwait(false);
            if (association is null ||
                !IsAttachmentStorageAssociationEligible(association))
            {
                continue;
            }

            candidates.AddRange(attachmentSet.Attachments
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
                    string.IsNullOrWhiteSpace(association.CorrelationId) ? attachment.CorrelationId : association.CorrelationId, attachment.RetryState, attachment)));
        }

        return candidates;
    }

    public async Task<ProjectConversationIngestionSource?> GetIngestionSourceAsync(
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

        ProjectConversationSourceEmailView? source = await GetSourceEmailAsync(tenantId, intakeId, cancellationToken).ConfigureAwait(false);
        ProjectConversationAttachmentSetView? attachmentSet = await GetAsync<ProjectConversationAttachmentSetView>(
            ProjectConversationAttachmentSetView.KeyFor(tenantId, intakeId),
            cancellationToken).ConfigureAwait(false);
        if (source is null || attachmentSet is null)
        {
            return null;
        }

        ProjectConversationIntakeIndex intakeIndex = await GetIntakeIndexAsync(tenantId, intakeId, cancellationToken).ConfigureAwait(false);
        ProjectConversationItemView? association = null;
        foreach (ProjectConversationItemRef itemRef in intakeIndex.Items)
        {
            if (!string.Equals(itemRef.ProjectId, projectId, StringComparison.Ordinal))
            {
                continue;
            }

            ProjectConversationItemView? candidate = await GetAsync<ProjectConversationItemView>(
                ProjectConversationItemView.KeyFor(tenantId, itemRef.ProjectId, itemRef.ItemId),
                cancellationToken).ConfigureAwait(false);
            if (candidate is not null
                && ProjectConversationItemView.IsAssociationContextKind(candidate.Kind)
                && string.Equals(candidate.AssociationId, associationId, StringComparison.Ordinal))
            {
                if (association is not null)
                {
                    return null;
                }

                association = candidate;
            }
        }

        if (association is null)
        {
            return null;
        }

        ProjectConversationItemView? pairedDecision = await GetAsync<ProjectConversationItemView>(
            ProjectConversationItemView.KeyFor(tenantId, projectId, ProjectConversationItemView.DecisionItemIdFor(associationId, association.SourceVersion)),
            cancellationToken).ConfigureAwait(false);
        if (ProjectConversationItemView.IsSupersededPriorProject(association, projectId, pairedDecision))
        {
            return null;
        }

        ProjectConversationIngestionAttachment[] attachments =
        [.. attachmentSet.Attachments
            .OrderBy(static attachment => attachment.Ordinal)
            .Select(static attachment => new ProjectConversationIngestionAttachment(
                attachment.ProviderAttachmentId,
                attachment.Ordinal + 1,
                attachment.ContentType))];
        return new ProjectConversationIngestionSource(
            tenantId,
            projectId,
            associationId,
            intakeId,
            source.SourceMailboxId,
            source.SourceProviderMessageId,
            attachments,
            Math.Max(association.SourceVersion, source.SourceVersion),
            association.CorrelationId);
    }

    public async Task<bool> UpsertAttachmentStorageOutcomeAsync(
        ProjectConversationAttachmentStorageOutcomeView outcome,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        string attachmentKey = ProjectConversationAttachmentSetView.KeyFor(outcome.TenantId, outcome.IntakeId);
        (bool changed, ProjectConversationAttachmentSetView? updated) = await TryUpdateIfChangedAsync<ProjectConversationAttachmentSetView>(
            attachmentKey,
            current => current is null
                ? null
                : current.Apply(attachment => attachment.WithStorageOutcome(outcome), outcome.SourceVersion, outcome.CorrelationId),
            cancellationToken).ConfigureAwait(false);
        if (!changed || updated is null) { return false; }

        ProjectConversationIntakeIndex intakeIndex = await GetIntakeIndexAsync(outcome.TenantId, outcome.IntakeId, cancellationToken).ConfigureAwait(false);
        bool materialized = false;
        foreach (ProjectConversationItemRef itemRef in intakeIndex.Items)
        {
            ProjectConversationItemView? association = await GetAsync<ProjectConversationItemView>(ProjectConversationItemView.KeyFor(outcome.TenantId, itemRef.ProjectId, itemRef.ItemId), cancellationToken).ConfigureAwait(false);
            if (association is not null &&
                ProjectConversationItemView.IsAssociationContextKind(association.Kind) &&
                string.Equals(association.AssociationId, outcome.AssociationId, StringComparison.Ordinal))
            {
                materialized |= await UpsertMaterializedAttachmentsAsync(updated, association, cancellationToken).ConfigureAwait(false);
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

        string attachmentKey = ProjectConversationAttachmentSetView.KeyFor(outcome.TenantId, outcome.IntakeId);
        (bool changed, ProjectConversationAttachmentSetView? updated) = await TryUpdateIfChangedAsync<ProjectConversationAttachmentSetView>(
            attachmentKey,
            current => current is null
                ? null
                : current.Apply(attachment => attachment.WithSafetyOutcome(outcome), outcome.SourceVersion, outcome.CorrelationId),
            cancellationToken).ConfigureAwait(false);
        if (!changed || updated is null) { return; }

        ProjectConversationIntakeIndex intakeIndex = await GetIntakeIndexAsync(outcome.TenantId, outcome.IntakeId, cancellationToken).ConfigureAwait(false);
        bool materialized = false;
        foreach (ProjectConversationItemRef itemRef in intakeIndex.Items)
        {
            ProjectConversationItemView? association = await GetAsync<ProjectConversationItemView>(ProjectConversationItemView.KeyFor(outcome.TenantId, itemRef.ProjectId, itemRef.ItemId), cancellationToken).ConfigureAwait(false);
            if (association is not null &&
                ProjectConversationItemView.IsAssociationContextKind(association.Kind) &&
                string.Equals(association.AssociationId, outcome.AssociationId, StringComparison.Ordinal))
            {
                materialized |= await UpsertMaterializedAttachmentsAsync(updated, association, cancellationToken).ConfigureAwait(false);
            }
        }

        if (materialized)
        {
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(outcome.TenantId, outcome.SourceVersion, outcome.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task<(bool Changed, TValue? Value)> TryUpdateIfChangedAsync<TValue>(
        string key,
        Func<TValue?, TValue?> update,
        CancellationToken cancellationToken)
        where TValue : class
    {
        for (int attempt = 1; attempt <= ReadModelWritePolicy.DefaultMaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadModelEntry<TValue> current = await store
                .GetAsync<TValue>(ChatBotReadModelStoreNames.StateStoreName, key, cancellationToken)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            TValue? next = update(current.Value);
            if (next is null || ReferenceEquals(current.Value, next))
            {
                return (false, current.Value);
            }

            bool saved = await store
                .TrySaveAsync(ChatBotReadModelStoreNames.StateStoreName, key, next, current.ETag ?? string.Empty, cancellationToken)
                .ConfigureAwait(false);
            if (saved)
            {
                return (true, next);
            }
        }

        throw new InvalidOperationException(
            $"Read-model write for key '{key}' in store '{ChatBotReadModelStoreNames.StateStoreName}' exceeded the optimistic-concurrency retry limit after {ReadModelWritePolicy.DefaultMaxAttempts} attempts.");
    }

    public async Task UpsertApprovalEventAsync(ApprovalEventView approval, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approval);
        await UpsertTenantProjectIndexAsync(approval.TenantId, approval.ProjectId, cancellationToken).ConfigureAwait(false);

        string approvalKey = ApprovalEventView.KeyFor(approval.TenantId, approval.ProjectId, approval.ApprovalId);
        ApprovalEventView? request = await GetApprovalRequestAsync(approvalKey, cancellationToken).ConfigureAwait(false);
        if (approval.EventKind is ApprovalEventKind.Request &&
            (request is null || approval.SourceVersion >= request.SourceVersion))
        {
            await SaveAsync(approvalKey, approval, cancellationToken)
                .ConfigureAwait(false);
            request = approval;
        }

        if (request is not null)
        {
            approval = approval.WithRequestContext(request);
        }

        bool written = await UpsertMaterializedApprovalEventAsync(approval, cancellationToken).ConfigureAwait(false);

        if (approval.EventKind is ApprovalEventKind.Request && request is not null && Equals(request, approval))
        {
            written |= await EnrichApprovalEventsWithRequestAsync(request, cancellationToken).ConfigureAwait(false);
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
        bool written = await UpsertMaterializedFailureStateEventAsync(failure, cancellationToken).ConfigureAwait(false);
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
        bool written = await UpsertMaterializedAiOutcomeEventAsync(outcome, cancellationToken).ConfigureAwait(false);
        if (!written)
        {
            return;
        }

        // SignalR carries only an advisory tenant-scoped nudge. The persisted read model remains authoritative, so
        // publish only after the outcome has been durably written and never put provider content on the
        // notification path.
        if (!string.IsNullOrWhiteSpace(outcome.AiResponseProgressState))
        {
            await _changePublisher
                .PublishProjectConversationChangedAsync(outcome.TenantId, cancellationToken)
                .ConfigureAwait(false);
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
        await UpsertTenantProjectIndexAsync(record.TenantId, record.ProjectId, cancellationToken).ConfigureAwait(false);
        string stateKey = TaskIntentStateKeyFor(record.TenantId, record.ProjectId, record.TaskIntentId);
        TaskIntentRecord? existing = await GetAsync<TaskIntentRecord>(stateKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null && !ShouldReplaceTaskIntent(existing, record))
        {
            return;
        }

        await SaveAsync(stateKey, record, cancellationToken)
            .ConfigureAwait(false);

        ProjectConversationIndex index = await GetIndexAsync(record.TenantId, record.ProjectId, cancellationToken).ConfigureAwait(false);
        bool materialized = false;
        foreach (string itemId in index.ItemIds)
        {
            string itemKey = ProjectConversationItemView.KeyFor(record.TenantId, record.ProjectId, itemId);
            ProjectConversationItemView? item = await GetAsync<ProjectConversationItemView>(itemKey, cancellationToken)
                .ConfigureAwait(false);
            if (item is not null && ShouldAttachTaskIntent(item, record))
            {
                await SaveAsync(itemKey, item.WithTaskIntent(record), cancellationToken)
                    .ConfigureAwait(false);
                materialized = true;
            }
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
        if (!marker.IsWellFormed())
        {
            return;
        }

        TaskIntentMarkerView sanitized = marker.StripExcerptTokens();
        ProjectConversationIndex index = await GetIndexAsync(sanitized.TenantId, sanitized.ProjectId, cancellationToken).ConfigureAwait(false);
        bool materialized = false;
        foreach (string itemId in index.ItemIds)
        {
            string itemKey = ProjectConversationItemView.KeyFor(sanitized.TenantId, sanitized.ProjectId, itemId);
            ProjectConversationItemView? item = await GetAsync<ProjectConversationItemView>(itemKey, cancellationToken)
                .ConfigureAwait(false);
            if (item is not null && ShouldAttachIntentMarker(item, sanitized))
            {
                ProjectConversationItemView updated = item.WithIntentMarker(sanitized);
                if (!ReferenceEquals(updated, item))
                {
                    await SaveAsync(itemKey, updated, cancellationToken)
                        .ConfigureAwait(false);
                    materialized = true;
                }
            }
        }

        if (materialized)
        {
            await UpsertTenantProjectIndexAsync(sanitized.TenantId, sanitized.ProjectId, cancellationToken).ConfigureAwait(false);
            await _changePublisher
                .PublishProjectConversationProjectionChangedAsync(sanitized.TenantId, sanitized.SourceVersion, sanitized.CorrelationId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task UpsertAiActionProposalAsync(
        string tenantId,
        AiActionProposalRecord proposal,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(proposal);
        if (string.IsNullOrWhiteSpace(proposal.AssociationId) ||
            proposal.EvidenceSnapshotSourceVersion is null)
        {
            return;
        }

        string proposalKey = ProposalStateKeyFor(tenantId, proposal.ProposalId);
        await SaveAsync(proposalKey, proposal, cancellationToken)
            .ConfigureAwait(false);

        string indexKey = ProposalAssociationIndexKeyFor(tenantId, proposal.AssociationId);
        ProjectConversationProposalAssociationIndex index = await GetProposalAssociationIndexAsync(tenantId, proposal.AssociationId, cancellationToken).ConfigureAwait(false);
        string[] proposalKeys = index.ProposalKeys
            .Concat([proposalKey])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        await SaveAsync(indexKey, new ProjectConversationProposalAssociationIndex(tenantId, proposal.AssociationId, proposalKeys), cancellationToken).ConfigureAwait(false);
    }

    public async Task UpsertProjectConversationMessageAsync(
        ProjectConversationMessageAppended message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ProjectConversationItemView item = ProjectConversationItemView.FromUserMessage(message);
        await UpsertAsync(item, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AiActionProposalRecord>> ReadAiActionProposalsForAssociationAsync(
        string tenantId,
        string associationId,
        long correctedSourceVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(associationId);
        ProjectConversationProposalAssociationIndex index = await GetProposalAssociationIndexAsync(tenantId, associationId, cancellationToken).ConfigureAwait(false);
        var proposals = new List<AiActionProposalRecord>();
        foreach (string proposalKey in index.ProposalKeys)
        {
            AiActionProposalRecord? proposal = await GetAsync<AiActionProposalRecord>(proposalKey, cancellationToken)
                .ConfigureAwait(false);
            if (proposal is not null &&
                string.Equals(proposal.AssociationId, associationId, StringComparison.Ordinal) &&
                proposal.EvidenceSnapshotSourceVersion is > 0 &&
                proposal.EvidenceSnapshotSourceVersion <= correctedSourceVersion)
            {
                proposals.Add(proposal);
            }
        }

        return proposals.OrderBy(static proposal => proposal.ProposalId, StringComparer.Ordinal).ToArray();
    }

    public async Task<TaskIntentRecord?> GetTaskIntentAsync(
        string tenantId,
        string projectId,
        string taskIntentId,
        CancellationToken cancellationToken = default)
    {
        TaskIntentRecord? record = await GetAsync<TaskIntentRecord>(TaskIntentStateKeyFor(tenantId, projectId, taskIntentId), cancellationToken).ConfigureAwait(false);
        return record is not null &&
            string.Equals(record.TenantId, tenantId, StringComparison.Ordinal) &&
            string.Equals(record.ProjectId, projectId, StringComparison.Ordinal)
                ? record
                : null;
    }

    public async Task<ProjectConversationPage> ReadPageAsync(
        string tenantId,
        string projectId,
        ProjectConversationCursorPosition? cursorPosition,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, 100);
        ProjectConversationIndex index = await GetIndexAsync(tenantId, projectId, cancellationToken).ConfigureAwait(false);
        List<ProjectConversationItemView> items = [];
        foreach (string itemId in index.ItemIds)
        {
            ProjectConversationItemView? item = await GetAsync<ProjectConversationItemView>(ProjectConversationItemView.KeyFor(tenantId, projectId, itemId), cancellationToken).ConfigureAwait(false);
            if (item is not null &&
                string.Equals(item.TenantId, tenantId, StringComparison.Ordinal) &&
                string.Equals(item.ProjectId, projectId, StringComparison.Ordinal))
            {
                items.Add(item);
            }
        }

        ProjectConversationItemView? latest = ProjectConversationItemView.LatestOf(items);
        ProjectConversationItemView[] pageItems = items
            .OrderByDescending(static item => item.OccurredAt)
            .ThenByDescending(static item => item.ItemId, StringComparer.Ordinal)
            .Where(item => cursorPosition is null ||
                item.OccurredAt < cursorPosition.OccurredAt ||
                (item.OccurredAt == cursorPosition.OccurredAt && string.CompareOrdinal(item.ItemId, cursorPosition.ItemId) < 0))
            .Take(pageSize + 1)
            .ToArray();
        bool hasMore = pageItems.Length > pageSize;
        ProjectConversationItemView[] visible = pageItems.Take(pageSize).ToArray();
        ProjectConversationCursorPosition? nextCursorPosition = hasMore && visible.Length > 0
            ? new ProjectConversationCursorPosition(visible[^1].OccurredAt, visible[^1].ItemId)
            : null;
        return new ProjectConversationPage(visible, nextCursorPosition, hasMore, pageSize, latest, items);
    }

    public async Task<IReadOnlyList<ProjectConversationItemView>> ReadAiContextPackageItemsAsync(
        string tenantId,
        string projectId,
        CancellationToken cancellationToken = default)
    {
        ProjectConversationIndex index = await GetIndexAsync(tenantId, projectId, cancellationToken).ConfigureAwait(false);
        List<ProjectConversationItemView> items = [];
        foreach (string itemId in index.ItemIds)
        {
            ProjectConversationItemView? item = await GetAsync<ProjectConversationItemView>(ProjectConversationItemView.KeyFor(tenantId, projectId, itemId), cancellationToken).ConfigureAwait(false);
            if (item is not null &&
                string.Equals(item.TenantId, tenantId, StringComparison.Ordinal) &&
                string.Equals(item.ProjectId, projectId, StringComparison.Ordinal))
            {
                items.Add(item);
            }
        }

        return ProjectConversationItemView.CurrentContextRows(items)
            .OrderBy(static item => item.OccurredAt)
            .ThenBy(static item => item.ItemId, StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<IReadOnlyList<string>> EnumerateTenantIdsAsync(CancellationToken cancellationToken = default)
    {
        ProjectConversationTenantIndex index = await GetTenantIndexAsync(cancellationToken).ConfigureAwait(false);
        return index.TenantIds;
    }

    public async Task<IReadOnlyList<AdminQueueSummaryProjectionItem>> ReadOperationalQueueItemsAsync(
        string tenantId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);

        FixedClock clock = new(nowUtc);
        IReadOnlyList<ApprovalEventView> approvals = await ReadApprovalEventsAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return ApprovalQueueItemBuilder.BuildPending(approvals, clock);
    }

    public async Task<IReadOnlyList<ApprovalEventView>> ReadApprovalEventsAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);

        ProjectConversationTenantProjectIndex tenantIndex = await GetTenantProjectIndexAsync(tenantId, cancellationToken).ConfigureAwait(false);
        List<ApprovalEventView> approvals = [];
        foreach (string projectId in tenantIndex.ProjectIds)
        {
            ProjectConversationIndex projectIndex = await GetIndexAsync(tenantId, projectId, cancellationToken).ConfigureAwait(false);
            foreach (string itemId in projectIndex.ItemIds)
            {
                ApprovalEventView? approval = await GetAsync<ApprovalEventView>(ApprovalEventStateKeyFor(tenantId, projectId, itemId), cancellationToken).ConfigureAwait(false);
                if (approval is not null &&
                    string.Equals(approval.TenantId, tenantId, StringComparison.Ordinal) &&
                    string.Equals(approval.ProjectId, projectId, StringComparison.Ordinal) &&
                    string.Equals(approval.StableItemId, itemId, StringComparison.Ordinal))
                {
                    approvals.Add(approval);
                }
            }
        }

        return approvals
            .OrderBy(static approval => approval.ProjectId, StringComparer.Ordinal)
            .ThenBy(static approval => approval.ApprovalId, StringComparer.Ordinal)
            .ThenBy(static approval => approval.SourceVersion)
            .ToArray();
    }

    private async Task<ApprovalEventView?> GetApprovalRequestAsync(string approvalKey, CancellationToken cancellationToken)
        => await GetAsync<ApprovalEventView>(approvalKey, cancellationToken)
            .ConfigureAwait(false);

    private async Task<ProjectConversationApprovalIndex> GetApprovalIndexAsync(
        string tenantId,
        string projectId,
        string approvalId,
        CancellationToken cancellationToken)
        => await GetAsync<ProjectConversationApprovalIndex>(ApprovalIndexKeyFor(tenantId, projectId, approvalId), cancellationToken).ConfigureAwait(false)
            ?? new ProjectConversationApprovalIndex(tenantId, projectId, approvalId, []);

    private async Task<ProjectConversationProposalAssociationIndex> GetProposalAssociationIndexAsync(
        string tenantId,
        string associationId,
        CancellationToken cancellationToken)
        => await GetAsync<ProjectConversationProposalAssociationIndex>(ProposalAssociationIndexKeyFor(tenantId, associationId), cancellationToken).ConfigureAwait(false)
            ?? new ProjectConversationProposalAssociationIndex(tenantId, associationId, []);

    private async Task<bool> UpsertMaterializedApprovalEventAsync(
        ApprovalEventView approval,
        CancellationToken cancellationToken)
    {
        string eventKey = ApprovalEventStateKeyFor(approval.TenantId, approval.ProjectId, approval.StableItemId);
        ApprovalEventView? existingEvent = await GetAsync<ApprovalEventView>(eventKey, cancellationToken)
            .ConfigureAwait(false);
        if (existingEvent is not null && existingEvent.SourceVersion > approval.SourceVersion)
        {
            return false;
        }

        await SaveAsync(eventKey, approval, cancellationToken)
            .ConfigureAwait(false);

        ProjectConversationItemView item = ProjectConversationItemView.FromApprovalEvent(approval);
        string itemKey = ProjectConversationItemView.KeyFor(item.TenantId, item.ProjectId, item.ItemId);
        ProjectConversationItemView? existing = await GetAsync<ProjectConversationItemView>(itemKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null && !ProjectConversationItemView.ShouldReplace(existing, item))
        {
            return false;
        }

        item = item.WithProjectedAt(existing, clock);
        if (existing is not null && Equals(existing, item))
        {
            return false;
        }

        await SaveAsync(itemKey, item, cancellationToken)
            .ConfigureAwait(false);

        ProjectConversationIndex index = await GetIndexAsync(item.TenantId, item.ProjectId, cancellationToken).ConfigureAwait(false);
        string[] itemIds = index.ItemIds.Concat([item.ItemId]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        await SaveAsync(IndexKeyFor(item.TenantId, item.ProjectId), new ProjectConversationIndex(item.TenantId, item.ProjectId, itemIds), cancellationToken).ConfigureAwait(false);

        ProjectConversationApprovalIndex approvalIndex = await GetApprovalIndexAsync(item.TenantId, item.ProjectId, approval.ApprovalId, cancellationToken).ConfigureAwait(false);
        string[] approvalItemIds = approvalIndex.ItemIds
            .Concat([item.ItemId])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        await SaveAsync(ApprovalIndexKeyFor(item.TenantId, item.ProjectId, approval.ApprovalId), new ProjectConversationApprovalIndex(item.TenantId, item.ProjectId, approval.ApprovalId, approvalItemIds), cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<bool> EnrichApprovalEventsWithRequestAsync(
        ApprovalEventView request,
        CancellationToken cancellationToken)
    {
        ProjectConversationApprovalIndex approvalIndex = await GetApprovalIndexAsync(request.TenantId, request.ProjectId, request.ApprovalId, cancellationToken).ConfigureAwait(false);
        bool enriched = false;
        foreach (string itemId in approvalIndex.ItemIds)
        {
            string eventKey = ApprovalEventStateKeyFor(request.TenantId, request.ProjectId, itemId);
            ApprovalEventView? existingEvent = await GetAsync<ApprovalEventView>(eventKey, cancellationToken)
                .ConfigureAwait(false);
            if (existingEvent is not null && existingEvent.EventKind is not ApprovalEventKind.Request)
            {
                enriched |= await UpsertMaterializedApprovalEventAsync(existingEvent.WithRequestContext(request), cancellationToken).ConfigureAwait(false);
            }
        }

        return enriched;
    }

    private async Task<bool> UpsertMaterializedFailureStateEventAsync(
        FailureStateEventView failure,
        CancellationToken cancellationToken)
    {
        string eventKey = FailureStateEventStateKeyFor(failure.TenantId, failure.ProjectId, failure.StableItemId);
        FailureStateEventView? existingEvent = await GetAsync<FailureStateEventView>(eventKey, cancellationToken)
            .ConfigureAwait(false);
        if (existingEvent is not null && existingEvent.SourceVersion > failure.SourceVersion)
        {
            return false;
        }

        await SaveAsync(eventKey, failure, cancellationToken)
            .ConfigureAwait(false);

        ProjectConversationItemView item = ProjectConversationItemView.FromFailureStateEvent(failure);
        string itemKey = ProjectConversationItemView.KeyFor(item.TenantId, item.ProjectId, item.ItemId);
        ProjectConversationItemView? existing = await GetAsync<ProjectConversationItemView>(itemKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null && !ProjectConversationItemView.ShouldReplace(existing, item))
        {
            return false;
        }

        item = item.WithProjectedAt(existing, clock);
        if (existing is not null && Equals(existing, item))
        {
            return false;
        }

        await SaveAsync(itemKey, item, cancellationToken)
            .ConfigureAwait(false);

        ProjectConversationIndex index = await GetIndexAsync(item.TenantId, item.ProjectId, cancellationToken).ConfigureAwait(false);
        string[] itemIds = index.ItemIds.Concat([item.ItemId]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        await SaveAsync(IndexKeyFor(item.TenantId, item.ProjectId), new ProjectConversationIndex(item.TenantId, item.ProjectId, itemIds), cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<bool> UpsertMaterializedAiOutcomeEventAsync(
        AiOutcomeEventView outcome,
        CancellationToken cancellationToken)
    {
        string eventKey = AiOutcomeEventStateKeyFor(outcome.TenantId, outcome.ProjectId, outcome.StableItemId);
        AiOutcomeEventView? existingEvent = await GetAsync<AiOutcomeEventView>(eventKey, cancellationToken)
            .ConfigureAwait(false);
        if (existingEvent is not null && existingEvent.SourceVersion > outcome.SourceVersion)
        {
            return false;
        }

        await SaveAsync(eventKey, outcome, cancellationToken)
            .ConfigureAwait(false);

        ProjectConversationItemView item = ProjectConversationItemView.FromAiOutcomeEvent(outcome);
        string itemKey = ProjectConversationItemView.KeyFor(item.TenantId, item.ProjectId, item.ItemId);
        ProjectConversationItemView? existing = await GetAsync<ProjectConversationItemView>(itemKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null && !ProjectConversationItemView.ShouldReplace(existing, item))
        {
            return false;
        }

        item = item.WithPreservedStartedSourceVersion(existing).WithProjectedAt(existing, clock);
        if (existing is not null && Equals(existing, item))
        {
            return false;
        }

        await SaveAsync(itemKey, item, cancellationToken)
            .ConfigureAwait(false);

        ProjectConversationIndex index = await GetIndexAsync(item.TenantId, item.ProjectId, cancellationToken).ConfigureAwait(false);
        string[] itemIds = index.ItemIds.Concat([item.ItemId]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        await SaveAsync(IndexKeyFor(item.TenantId, item.ProjectId), new ProjectConversationIndex(item.TenantId, item.ProjectId, itemIds), cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<ProjectConversationIndex> GetIndexAsync(
        string tenantId,
        string projectId,
        CancellationToken cancellationToken)
        => await GetAsync<ProjectConversationIndex>(IndexKeyFor(tenantId, projectId), cancellationToken).ConfigureAwait(false)
            ?? new ProjectConversationIndex(tenantId, projectId, []);

    private sealed class FixedClock(DateTimeOffset now) : ISystemClock
    {
        public DateTimeOffset UtcNow { get; } = now.ToUniversalTime();
    }

    private async Task<ProjectConversationTenantIndex> GetTenantIndexAsync(CancellationToken cancellationToken)
        => await GetAsync<ProjectConversationTenantIndex>(TenantIndexKey(), cancellationToken)
            .ConfigureAwait(false)
            ?? new ProjectConversationTenantIndex([]);

    private async Task<ProjectConversationTenantProjectIndex> GetTenantProjectIndexAsync(
        string tenantId,
        CancellationToken cancellationToken)
        => await GetAsync<ProjectConversationTenantProjectIndex>(TenantProjectIndexKeyFor(tenantId), cancellationToken)
            .ConfigureAwait(false)
            ?? new ProjectConversationTenantProjectIndex(tenantId, []);

    private async Task UpsertTenantProjectIndexAsync(
        string tenantId,
        string projectId,
        CancellationToken cancellationToken)
    {
        ProjectConversationTenantIndex tenantIndex = await GetTenantIndexAsync(cancellationToken).ConfigureAwait(false);
        string[] tenantIds = tenantIndex.TenantIds
            .Concat([tenantId])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        await SaveAsync(TenantIndexKey(), new ProjectConversationTenantIndex(tenantIds), cancellationToken)
            .ConfigureAwait(false);

        ProjectConversationTenantProjectIndex projectIndex = await GetTenantProjectIndexAsync(tenantId, cancellationToken).ConfigureAwait(false);
        string[] projectIds = projectIndex.ProjectIds
            .Concat([projectId])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        await SaveAsync(TenantProjectIndexKeyFor(tenantId), new ProjectConversationTenantProjectIndex(tenantId, projectIds), cancellationToken).ConfigureAwait(false);
    }

    private async Task<ProjectConversationIntakeIndex> GetIntakeIndexAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken)
        => await GetAsync<ProjectConversationIntakeIndex>(IntakeIndexKeyFor(tenantId, intakeId), cancellationToken).ConfigureAwait(false)
            ?? new ProjectConversationIntakeIndex(tenantId, intakeId, []);

    private async Task<ProjectConversationParticipantIndex> GetParticipantIndexAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken)
        => await GetAsync<ProjectConversationParticipantIndex>(ParticipantIndexKeyFor(tenantId, intakeId), cancellationToken).ConfigureAwait(false)
            ?? new ProjectConversationParticipantIndex(tenantId, intakeId, []);

    private async Task<ProjectConversationAttachmentIndex> GetAttachmentIndexAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken)
        => await GetAsync<ProjectConversationAttachmentIndex>(AttachmentIndexKeyFor(tenantId, intakeId), cancellationToken).ConfigureAwait(false)
            ?? new ProjectConversationAttachmentIndex(tenantId, intakeId, []);

    private async Task MaterializeParticipantsForAssociationAsync(
        ProjectConversationItemView association,
        CancellationToken cancellationToken)
    {
        ProjectConversationParticipantIndex participantIndex = await GetParticipantIndexAsync(association.TenantId, association.IntakeId, cancellationToken).ConfigureAwait(false);
        foreach (string participantKey in participantIndex.ParticipantKeys)
        {
            ParticipantResolutionView? participant = await GetAsync<ParticipantResolutionView>(participantKey, cancellationToken)
                .ConfigureAwait(false);
            if (participant is not null)
            {
                await UpsertMaterializedParticipantAsync(participant, association, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task MaterializeAttachmentsForAssociationAsync(
        ProjectConversationItemView association,
        CancellationToken cancellationToken)
    {
        ProjectConversationAttachmentIndex attachmentIndex = await GetAttachmentIndexAsync(association.TenantId, association.IntakeId, cancellationToken).ConfigureAwait(false);
        foreach (string attachmentKey in attachmentIndex.AttachmentKeys)
        {
            ProjectConversationAttachmentSetView? attachmentSet = await GetAsync<ProjectConversationAttachmentSetView>(attachmentKey, cancellationToken)
                .ConfigureAwait(false);
            if (attachmentSet is not null)
            {
                await UpsertMaterializedAttachmentsAsync(attachmentSet, association, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<bool> UpsertMaterializedParticipantAsync(
        ParticipantResolutionView participant,
        ProjectConversationItemView association,
        CancellationToken cancellationToken)
    {
        ProjectConversationItemView item = ProjectConversationItemView.FromParticipant(participant, association);
        string itemKey = ProjectConversationItemView.KeyFor(item.TenantId, item.ProjectId, item.ItemId);
        ProjectConversationItemView? existing = await GetAsync<ProjectConversationItemView>(itemKey, cancellationToken)
            .ConfigureAwait(false);
        ProjectConversationIndex index = await GetIndexAsync(item.TenantId, item.ProjectId, cancellationToken).ConfigureAwait(false);
        bool indexed = index.ItemIds.Contains(item.ItemId, StringComparer.Ordinal);
        if (existing is not null && !ProjectConversationItemView.ShouldReplace(existing, item))
        {
            return false;
        }

        if (existing is not null && existing.IsEquivalentTo(item) && indexed)
        {
            return false;
        }

        if (existing is null || !existing.IsEquivalentTo(item))
        {
            item = item.WithProjectedAt(existing, clock);
            await SaveAsync(itemKey, item, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!indexed)
        {
            string[] itemIds = index.ItemIds.Concat([item.ItemId]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            await SaveAsync(IndexKeyFor(item.TenantId, item.ProjectId), new ProjectConversationIndex(item.TenantId, item.ProjectId, itemIds), cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private async Task<bool> UpsertMaterializedAttachmentsAsync(
        ProjectConversationAttachmentSetView attachmentSet,
        ProjectConversationItemView association,
        CancellationToken cancellationToken)
    {
        bool written = false;
        foreach (ProjectConversationAttachmentReferenceView attachment in attachmentSet.Attachments)
        {
            ProjectConversationItemView item = ProjectConversationItemView.FromAttachment(attachment, association);
            string itemKey = ProjectConversationItemView.KeyFor(item.TenantId, item.ProjectId, item.ItemId);
            ProjectConversationItemView? existing = await GetAsync<ProjectConversationItemView>(itemKey, cancellationToken)
                .ConfigureAwait(false);
            if (existing is not null && !ProjectConversationItemView.ShouldReplace(existing, item))
            {
                continue;
            }

            item = item.PreserveReviews(existing).WithProjectedAt(existing, clock);
            await SaveAsync(itemKey, item, cancellationToken)
                .ConfigureAwait(false);

            ProjectConversationIndex index = await GetIndexAsync(item.TenantId, item.ProjectId, cancellationToken).ConfigureAwait(false);
            string[] itemIds = index.ItemIds.Concat([item.ItemId]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            await SaveAsync(IndexKeyFor(item.TenantId, item.ProjectId), new ProjectConversationIndex(item.TenantId, item.ProjectId, itemIds), cancellationToken).ConfigureAwait(false);
            written = true;
        }

        return written;
    }

    private static string IndexKeyFor(string tenantId, string projectId)
        => $"{ProjectConversationKeySegment.ProjectItemPrefix(tenantId, projectId)}index";

    private static string TenantIndexKey()
        => "project-conversation:tenants:index";

    private static string TenantProjectIndexKeyFor(string tenantId)
        => $"{ProjectConversationKeySegment.Encode(tenantId)}:project-conversation:projects:index";

    private static string IntakeIndexKeyFor(string tenantId, string intakeId)
        => $"{ProjectConversationKeySegment.Encode(tenantId)}:project-conversation:{ProjectConversationKeySegment.EncodeIntakeId(intakeId)}:items";

    private static bool IsAttachmentStorageAssociationEligible(ProjectConversationItemView item)
        => ProjectConversationItemView.IsAssociationContextKind(item.Kind) &&
            item.LifecycleState is LifecycleState.Associated or LifecycleState.Corrected &&
            !ProjectConversationItemView.IsSupersededPriorProject(item, item.ProjectId, null) &&
            string.IsNullOrWhiteSpace(item.SupersededByAssociationId) &&
            item.IsCorrectedContextStale is not true;

    private static string ParticipantIndexKeyFor(string tenantId, string intakeId)
        => $"{ProjectConversationKeySegment.Encode(tenantId)}:project-conversation:{ProjectConversationKeySegment.EncodeIntakeId(intakeId)}:participants";

    private static string AttachmentIndexKeyFor(string tenantId, string intakeId)
        => $"{ProjectConversationKeySegment.Encode(tenantId)}:project-conversation:{ProjectConversationKeySegment.EncodeIntakeId(intakeId)}:attachments";

    private static string ApprovalIndexKeyFor(string tenantId, string projectId, string approvalId)
        => $"{ProjectConversationKeySegment.ProjectItemPrefix(tenantId, projectId)}approval:{ProjectConversationKeySegment.Encode(approvalId)}:items";

    private static string ApprovalEventStateKeyFor(string tenantId, string projectId, string itemId)
        => $"{ProjectConversationKeySegment.ProjectItemPrefix(tenantId, projectId)}approval-event:{ProjectConversationKeySegment.Encode(itemId)}";

    private static string FailureStateEventStateKeyFor(string tenantId, string projectId, string itemId)
        => $"{ProjectConversationKeySegment.ProjectItemPrefix(tenantId, projectId)}failure-state:{ProjectConversationKeySegment.Encode(itemId)}";

    private static string AiOutcomeEventStateKeyFor(string tenantId, string projectId, string itemId)
        => $"{ProjectConversationKeySegment.ProjectItemPrefix(tenantId, projectId)}ai-outcome:{ProjectConversationKeySegment.Encode(itemId)}";

    private static string TaskIntentStateKeyFor(string tenantId, string projectId, string taskIntentId)
        => ProjectConversationKeySegment.TaskIntentKey(tenantId, projectId, taskIntentId);

    private static string ProposalStateKeyFor(string tenantId, string proposalId)
        => $"{ProjectConversationKeySegment.Encode(tenantId)}:project-conversation:proposal:{ProjectConversationKeySegment.Encode(proposalId)}";

    private static string ProposalAssociationIndexKeyFor(string tenantId, string associationId)
        => $"{ProjectConversationKeySegment.Encode(tenantId)}:project-conversation:association:{ProjectConversationKeySegment.Encode(associationId)}:proposals";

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

    private async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken)
        where T : class
        => (await store
            .GetAsync<T>(ChatBotReadModelStoreNames.StateStoreName, key, cancellationToken)
            .ConfigureAwait(false)).Value;

    private async Task<T> SaveAsync<T>(string key, T value, CancellationToken cancellationToken)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        return await ReadModelWritePolicy
            .UpdateAsync<T>(
                store,
                ChatBotReadModelStoreNames.StateStoreName,
                key,
                current => MergeOnSave(current, value),
                new ReadModelWriteContext(Category: typeof(T).Name, ProjectionType: ProjectionType),
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    private static T MergeOnSave<T>(T? current, T incoming)
        where T : class
    {
        if (current is ProjectConversationIndex currentIndex && incoming is ProjectConversationIndex incomingIndex)
        {
            return (T)(object)(incomingIndex with
            {
                ItemIds = currentIndex.ItemIds
                    .Concat(incomingIndex.ItemIds)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToArray(),
            });
        }

        if (current is ProjectConversationIntakeIndex currentIntake && incoming is ProjectConversationIntakeIndex incomingIntake)
        {
            return (T)(object)(incomingIntake with
            {
                Items = currentIntake.Items
                    .Concat(incomingIntake.Items)
                    .Distinct()
                    .OrderBy(static item => item.ProjectId, StringComparer.Ordinal)
                    .ThenBy(static item => item.ItemId, StringComparer.Ordinal)
                    .ToArray(),
            });
        }

        return incoming;
    }

    private sealed record ProjectConversationIndex(
        string TenantId,
        string ProjectId,
        IReadOnlyList<string> ItemIds);

    private sealed record ProjectConversationTenantIndex(IReadOnlyList<string> TenantIds);

    private sealed record ProjectConversationTenantProjectIndex(
        string TenantId,
        IReadOnlyList<string> ProjectIds);

    private sealed record ProjectConversationIntakeIndex(
        string TenantId,
        string IntakeId,
        IReadOnlyList<ProjectConversationItemRef> Items);

    private sealed record ProjectConversationParticipantIndex(
        string TenantId,
        string IntakeId,
        IReadOnlyList<string> ParticipantKeys);

    private sealed record ProjectConversationAttachmentIndex(
        string TenantId,
        string IntakeId,
        IReadOnlyList<string> AttachmentKeys);

    private sealed record ProjectConversationApprovalIndex(
        string TenantId,
        string ProjectId,
        string ApprovalId,
        IReadOnlyList<string> ItemIds);

    private sealed record ProjectConversationProposalAssociationIndex(
        string TenantId,
        string AssociationId,
        IReadOnlyList<string> ProposalKeys);

    private sealed record ProjectConversationItemRef(string ProjectId, string ItemId);
}
