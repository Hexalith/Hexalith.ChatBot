using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed record ProjectConversationAttachmentStorageOutcomeView(
    string TenantId,
    string ProjectId,
    string AssociationId,
    string IntakeId,
    string ProviderAttachmentId,
    int Ordinal,
    ProjectConversationAttachmentStatus StorageStatus,
    string? FolderId,
    string? FileId,
    string DuplicateState,
    string RetryState,
    string AiContextEligibility,
    IReadOnlyList<string> AllowedActions,
    long SourceVersion,
    string CorrelationId)
{
    /// <summary>Unique invocation installing the provisional confirmation fence.</summary>
    internal string? SubmissionFenceId { get; init; }

    /// <summary>Original immutable reference for compare-and-set and exact non-submission rollback.</summary>
    internal ProjectConversationAttachmentReferenceView? BeforeSubmission { get; init; }

    /// <summary>True only when this invocation has made no call to Folders.</summary>
    internal bool UndoUnsubmitted { get; init; }

    public static ProjectConversationAttachmentStorageOutcomeView Stored(
        ProjectConversationAttachmentStorageCandidate candidate,
        string folderId,
        string fileId,
        string duplicateState,
        string retryState,
        string aiContextEligibility,
        IReadOnlyList<string> allowedActions,
        long sourceVersion,
        string correlationId)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentException.ThrowIfNullOrWhiteSpace(folderId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileId);

        return new ProjectConversationAttachmentStorageOutcomeView(
            candidate.TenantId,
            candidate.ProjectId,
            candidate.AssociationId,
            candidate.IntakeId,
            candidate.ProviderAttachmentId,
            candidate.Ordinal,
            ProjectConversationAttachmentStatus.Captured,
            folderId,
            fileId,
            duplicateState,
            retryState,
            aiContextEligibility,
            allowedActions,
            sourceVersion,
            correlationId);
    }

    public static ProjectConversationAttachmentStorageOutcomeView Failed(
        ProjectConversationAttachmentStorageCandidate candidate,
        ProjectConversationAttachmentStatus status,
        string duplicateState,
        string retryState,
        string aiContextEligibility,
        long sourceVersion,
        string correlationId)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (status is ProjectConversationAttachmentStatus.Captured)
        {
            throw new ArgumentOutOfRangeException(nameof(status), "Failure outcomes must not claim captured storage.");
        }

        return new ProjectConversationAttachmentStorageOutcomeView(
            candidate.TenantId,
            candidate.ProjectId,
            candidate.AssociationId,
            candidate.IntakeId,
            candidate.ProviderAttachmentId,
            candidate.Ordinal,
            status,
            null,
            null,
            duplicateState,
            retryState,
            aiContextEligibility,
            [],
            sourceVersion,
            correlationId);
    }
}
