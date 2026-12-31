using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Client;

public interface IChatBotClient
{
    Task<CommandSubmissionResponse> SubmitAsync(
        IChatBotCommand command,
        string? correlationId = null,
        string? taskId = null,
        ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api,
        CancellationToken cancellationToken = default);

    Task<CommandSubmissionResponse> SubmitWithCommandIdAsync(
        IChatBotCommand command,
        string commandId,
        string? correlationId = null,
        string? taskId = null,
        ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Caller-stable command identifiers are not supported by this client implementation.");

    Task<OperationStatus> GetOperationStatusAsync(
        string operationId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default);

    Task<OperationAuditHistory> GetOperationAuditHistoryAsync(
        string operationId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default);

    Task<AssociationRoutingStatus> GetAssociationRoutingStatusAsync(
        string associationId,
        string? correlationId = null,
        string? taskId = null,
        string? intakeId = null,
        CancellationToken cancellationToken = default);

    /// <summary>Reads metadata-only association explanation scoped to an authorized Project for "Why this project".</summary>
    Task<AssociationRoutingStatus> GetProjectAssociationExplanationAsync(
        string projectId,
        string associationId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default)
        => GetAssociationRoutingStatusAsync(associationId, correlationId, taskId, intakeId: null, cancellationToken);

    /// <summary>Reads the metadata-only tenant summary for a review queue family.</summary>
    Task<TenantReviewQueueSummary> GetTenantReviewQueueSummaryAsync(
        ReviewQueueFamily family,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Tenant review queues are not supported by this client implementation.");

    /// <summary>Reads the review queue rows visible to the caller for a project.</summary>
    Task<ProjectReviewQueue> GetProjectReviewQueueAsync(
        string projectId,
        ReviewQueueFamily family,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Project review queues are not supported by this client implementation.");

    Task<ProjectConversationResponse> GetProjectConversationAsync(
        string projectId,
        string? cursor = null,
        int pageSize = 25,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default);

    Task<TaskIntentReview> GetTaskIntentReviewAsync(
        string projectId,
        string taskIntentId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Task-intent review reads are not supported by this client implementation.");

    // Story 9.3 (S9): metadata-only reads of the tenant compliance audit chain. Default-throwing so existing test
    // fakes that pre-date the surface keep compiling; the production ChatBotClient and the surface fakes override them.
    Task<ComplianceAuditSearchView> SearchComplianceAuditRecordsAsync(
        ComplianceAuditQuery query,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Compliance audit search is not supported by this client implementation.");

    Task<ComplianceAuditDetailView> GetComplianceAuditDetailAsync(
        string auditRecordRef,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Compliance audit detail is not supported by this client implementation.");

    /// <summary>Reads an authorized, metadata-only immutable mailbox source record.</summary>
    Task<MailboxSourceRecordResponse> GetMailboxSourceRecordAsync(
        string intakeId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Mailbox source record reads are not supported by this client implementation.");

    /// <summary>Reads safe projection status for a mailbox source the human caller is authorized to inspect.</summary>
    Task<MailboxAssociationContextStatus> GetMailboxAssociationContextAsync(
        string intakeId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Mailbox association context reads are not supported by this client implementation.");
}
