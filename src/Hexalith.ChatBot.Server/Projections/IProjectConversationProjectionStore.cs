using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Governance.Conversations;

namespace Hexalith.ChatBot.Server.Projections;

internal interface IProjectConversationProjectionStore
{
    Task UpsertAsync(ProjectConversationItemView item, CancellationToken cancellationToken = default);

    Task<ProjectConversationSourceEmailView?> GetSourceEmailAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken = default);

    /// <summary>Reads an immutable source email projection by tenant and intake ID with zero Project association side effects.</summary>
    Task<ProjectConversationSourceEmailView?> ReadSourceEmailAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken = default);

    Task UpsertSourceEmailAsync(
        ProjectConversationSourceEmailView source,
        CancellationToken cancellationToken = default);

    Task UpsertParticipantResolutionAsync(
        ParticipantResolutionView participant,
        CancellationToken cancellationToken = default);

    Task UpsertAttachmentReferencesAsync(
        ProjectConversationAttachmentSetView attachments,
        CancellationToken cancellationToken = default);

    Task<ProjectConversationIngestionSource?> GetIngestionSourceAsync(
        string tenantId,
        string projectId,
        string associationId,
        string intakeId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProjectConversationAttachmentStorageCandidate>> GetAttachmentStorageCandidatesAsync(
        string tenantId,
        string intakeId,
        CancellationToken cancellationToken = default);

    /// <summary>Returns true only if this invocation applied its storage transition to the current reference.</summary>
    Task<bool> UpsertAttachmentStorageOutcomeAsync(
        ProjectConversationAttachmentStorageOutcomeView outcome,
        CancellationToken cancellationToken = default);

    Task UpsertAttachmentSafetyOutcomeAsync(
        ProjectConversationAttachmentSafetyOutcomeView outcome,
        CancellationToken cancellationToken = default);

    Task UpsertApprovalEventAsync(
        ApprovalEventView approval,
        CancellationToken cancellationToken = default);

    Task UpsertFailureStateEventAsync(
        FailureStateEventView failure,
        CancellationToken cancellationToken = default);

    Task UpsertAiOutcomeEventAsync(
        AiOutcomeEventView outcome,
        CancellationToken cancellationToken = default);

    Task UpsertTaskIntentAsync(
        TaskIntentRecord record,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Projects a metadata-only task-intent classification marker onto matching conversation items with zero command or Project side effects.
    /// </summary>
    Task UpsertTaskIntentMarkerAsync(
        TaskIntentMarkerView marker,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    Task UpsertProjectConversationMessageAsync(
        ProjectConversationMessageAppended message,
        CancellationToken cancellationToken = default);

    Task UpsertAiActionProposalAsync(
        string tenantId,
        AiActionProposalRecord proposal,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AiActionProposalRecord>> ReadAiActionProposalsForAssociationAsync(
        string tenantId,
        string associationId,
        long correctedSourceVersion,
        CancellationToken cancellationToken = default);

    Task<TaskIntentRecord?> GetTaskIntentAsync(
        string tenantId,
        string projectId,
        string taskIntentId,
        CancellationToken cancellationToken = default);

    Task<ProjectConversationPage> ReadPageAsync(
        string tenantId,
        string projectId,
        ProjectConversationCursorPosition? cursorPosition,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProjectConversationItemView>> ReadAiContextPackageItemsAsync(
        string tenantId,
        string projectId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> EnumerateTenantIdsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdminQueueSummaryProjectionItem>> ReadOperationalQueueItemsAsync(
        string tenantId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ApprovalEventView>> ReadApprovalEventsAsync(
        string tenantId,
        CancellationToken cancellationToken = default);
}
