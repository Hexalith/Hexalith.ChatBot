using System.Text.RegularExpressions;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;

namespace Hexalith.ChatBot.Client;

public sealed partial class ChatBotClient : IChatBotClient
{
    private readonly IClient _transportClient;

    public ChatBotClient(IClient transportClient)
    {
        _transportClient = transportClient ?? throw new ArgumentNullException(nameof(transportClient));
    }

    public Task<CommandSubmissionResponse> SubmitAsync(
        IChatBotCommand command,
        string? correlationId = null,
        string? taskId = null,
        ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api,
        CancellationToken cancellationToken = default)
        => SubmitWithCommandIdAsync(command, ChatBotCommandId.New().Value, correlationId, taskId, origin, cancellationToken);

    public Task<CommandSubmissionResponse> SubmitWithCommandIdAsync(
        IChatBotCommand command,
        string commandId,
        string? correlationId = null,
        string? taskId = null,
        ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!ChatBotCommandId.TryParse(commandId, out ChatBotCommandId parsedCommandId))
        {
            throw new ArgumentException("Command identifiers must be ULIDs.", nameof(commandId));
        }

        string commandType = ResolveCommandType(command);
        string effectiveCorrelationId = NormalizeCorrelationId(correlationId);
        string? effectiveTaskId = NormalizeTaskId(taskId);

        var request = new CommandSubmissionRequest
        {
            CommandId = parsedCommandId.Value,
            CommandType = commandType,
            Command = command,
            RequestSchemaVersion = CommandSubmissionRequestRequestSchemaVersion.V1,
            Origin = ToGeneratedOrigin(origin),
        };

        return _transportClient.SubmitCommandAsync(effectiveCorrelationId, effectiveTaskId, request, cancellationToken);
    }

    // First-party adapters (e.g. the UI) declare their surface here so it travels to the gateway and into
    // the audit envelope. Maps the closed Contracts enum to the generated wire enum (identical members).
    private static SurfaceOrigin ToGeneratedOrigin(ChatBotSurfaceOrigin origin)
        => origin switch
        {
            ChatBotSurfaceOrigin.Ui => SurfaceOrigin.Ui,
            ChatBotSurfaceOrigin.Api => SurfaceOrigin.Api,
            ChatBotSurfaceOrigin.Cli => SurfaceOrigin.Cli,
            ChatBotSurfaceOrigin.Mcp => SurfaceOrigin.Mcp,
            ChatBotSurfaceOrigin.Worker => SurfaceOrigin.Worker,
            ChatBotSurfaceOrigin.Mailbox => SurfaceOrigin.Mailbox,
            ChatBotSurfaceOrigin.Ai => SurfaceOrigin.Ai,
            _ => SurfaceOrigin.Api,
        };

    public Task<OperationStatus> GetOperationStatusAsync(
        string operationId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default)
    {
        if (!ChatBotTaskId.TryParse(operationId, out ChatBotTaskId parsedOperationId))
        {
            throw new ArgumentException("Operation identifiers must be ULIDs.", nameof(operationId));
        }

        string effectiveCorrelationId = NormalizeCorrelationId(correlationId);
        string? effectiveTaskId = NormalizeTaskId(taskId);
        return _transportClient.GetOperationStatusAsync(parsedOperationId.Value, effectiveCorrelationId, effectiveTaskId, cancellationToken);
    }

    public Task<OperationAuditHistory> GetOperationAuditHistoryAsync(
        string operationId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default)
    {
        if (!ChatBotTaskId.TryParse(operationId, out ChatBotTaskId parsedOperationId))
        {
            throw new ArgumentException("Operation identifiers must be ULIDs.", nameof(operationId));
        }

        string effectiveCorrelationId = NormalizeCorrelationId(correlationId);
        string? effectiveTaskId = NormalizeTaskId(taskId);
        return _transportClient.GetOperationAuditHistoryAsync(parsedOperationId.Value, effectiveCorrelationId, effectiveTaskId, cancellationToken);
    }

    public Task<AssociationRoutingStatus> GetAssociationRoutingStatusAsync(
        string associationId,
        string? correlationId = null,
        string? taskId = null,
        string? intakeId = null,
        CancellationToken cancellationToken = default)
        => GetAssociationRoutingStatusCoreAsync(associationId, correlationId, taskId, intakeId, projectId: null, cancellationToken);

    /// <inheritdoc />
    public Task<AssociationRoutingStatus> GetProjectAssociationExplanationAsync(
        string projectId,
        string associationId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(projectId) ||
            projectId.Contains("..", StringComparison.Ordinal) ||
            !SafeProjectIdPattern().IsMatch(projectId))
        {
            throw new ArgumentException("Project identifiers must be stable metadata identifiers.", nameof(projectId));
        }

        return GetAssociationRoutingStatusCoreAsync(associationId, correlationId, taskId, intakeId: null, projectId, cancellationToken);
    }

    private Task<AssociationRoutingStatus> GetAssociationRoutingStatusCoreAsync(
        string associationId,
        string? correlationId,
        string? taskId,
        string? intakeId,
        string? projectId,
        CancellationToken cancellationToken)
    {
        if (!AssociationWorkflowId.TryParse(associationId, out AssociationWorkflowId parsedAssociationId))
        {
            throw new ArgumentException("Association identifiers must be ULIDs.", nameof(associationId));
        }

        string? effectiveIntakeId = null;
        if (intakeId is not null)
        {
            if (!MailboxMessageIntakeId.TryParse(intakeId, out MailboxMessageIntakeId parsedIntakeId) ||
                !string.Equals(parsedIntakeId.Value, intakeId, StringComparison.Ordinal))
            {
                throw new ArgumentException("Mailbox intake identifiers must be canonical uppercase ULIDs.", nameof(intakeId));
            }

            effectiveIntakeId = parsedIntakeId.Value;
        }

        string effectiveCorrelationId = NormalizeCorrelationId(correlationId);
        string? effectiveTaskId = NormalizeTaskId(taskId);
        return _transportClient.GetAssociationRoutingStatusAsync(
            parsedAssociationId.Value,
            effectiveIntakeId,
            projectId,
            effectiveCorrelationId,
            effectiveTaskId,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<TenantReviewQueueSummary> GetTenantReviewQueueSummaryAsync(
        ReviewQueueFamily family,
        CancellationToken cancellationToken = default)
        => _transportClient.ReadTenantReviewQueueSummaryAsync(family, NormalizeCorrelationId(null), cancellationToken);

    /// <inheritdoc />
    public Task<ProjectReviewQueue> GetProjectReviewQueueAsync(
        string projectId,
        ReviewQueueFamily family,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(projectId) || !SafeProjectIdPattern().IsMatch(projectId))
        {
            throw new ArgumentException("Project identifiers must be stable metadata identifiers.", nameof(projectId));
        }

        return _transportClient.ReadProjectReviewQueueAsync(family, projectId, null, NormalizeCorrelationId(null), cancellationToken);
    }

    public Task<ProjectConversationResponse> GetProjectConversationAsync(
        string projectId,
        string? cursor = null,
        int pageSize = 25,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(projectId) ||
            projectId.Contains("..", StringComparison.Ordinal) ||
            !SafeProjectIdPattern().IsMatch(projectId))
        {
            throw new ArgumentException("Project identifiers must be stable metadata identifiers.", nameof(projectId));
        }

        if (pageSize is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), pageSize, "Page size must be between 1 and 100.");
        }

        string effectiveCorrelationId = NormalizeCorrelationId(correlationId);
        string? effectiveTaskId = NormalizeTaskId(taskId);
        return _transportClient.GetProjectConversationAsync(
            projectId,
            cursor,
            pageSize,
            effectiveCorrelationId,
            effectiveTaskId,
            null,
            cancellationToken);
    }

    public Task<TaskIntentReview> GetTaskIntentReviewAsync(
        string projectId,
        string taskIntentId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default)
    {
        if (!SafeProjectIdPattern().IsMatch(projectId))
        {
            throw new ArgumentException("Project identifiers must be stable metadata identifiers.", nameof(projectId));
        }

        if (!SafeProjectIdPattern().IsMatch(taskIntentId))
        {
            throw new ArgumentException("Task intent identifiers must be stable metadata identifiers.", nameof(taskIntentId));
        }

        string effectiveCorrelationId = NormalizeCorrelationId(correlationId);
        string? effectiveTaskId = NormalizeTaskId(taskId);
        return _transportClient.GetTaskIntentReviewAsync(
            projectId,
            taskIntentId,
            effectiveCorrelationId,
            effectiveTaskId,
            cancellationToken);
    }

    public Task<ComplianceAuditSearchView> SearchComplianceAuditRecordsAsync(
        ComplianceAuditQuery query,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _transportClient.SearchComplianceAuditRecordsAsync(query, NormalizeCorrelationId(correlationId), cancellationToken);
    }

    public Task<ComplianceAuditDetailView> GetComplianceAuditDetailAsync(
        string auditRecordRef,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(auditRecordRef))
        {
            throw new ArgumentException("Audit record references must be non-empty safe tokens.", nameof(auditRecordRef));
        }

        return _transportClient.GetComplianceAuditDetailAsync(auditRecordRef, NormalizeCorrelationId(correlationId), cancellationToken);
    }

    public Task<MailboxSourceRecordResponse> GetMailboxSourceRecordAsync(
        string intakeId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default)
    {
        if (!MailboxMessageIntakeId.TryParse(intakeId, out MailboxMessageIntakeId parsedIntakeId) ||
            !string.Equals(parsedIntakeId.Value, intakeId, StringComparison.Ordinal))
        {
            throw new ArgumentException("Mailbox intake identifiers must be canonical uppercase ULIDs.", nameof(intakeId));
        }

        string effectiveCorrelationId = NormalizeCorrelationId(correlationId);
        string? effectiveTaskId = NormalizeTaskId(taskId);
        return _transportClient.GetMailboxSourceRecordAsync(parsedIntakeId.Value, effectiveCorrelationId, effectiveTaskId, cancellationToken);
    }

    /// <inheritdoc />
    public Task<MailboxAssociationContextStatus> GetMailboxAssociationContextAsync(
        string intakeId,
        string? correlationId = null,
        string? taskId = null,
        CancellationToken cancellationToken = default)
    {
        if (!MailboxMessageIntakeId.TryParse(intakeId, out MailboxMessageIntakeId parsed) ||
            !string.Equals(parsed.Value, intakeId, StringComparison.Ordinal))
        {
            throw new ArgumentException("Mailbox intake identifiers must be canonical uppercase ULIDs.", nameof(intakeId));
        }

        return _transportClient.GetMailboxAssociationContextAsync(
            parsed.Value,
            NormalizeCorrelationId(correlationId),
            NormalizeTaskId(taskId),
            cancellationToken);
    }

    private static string ResolveCommandType(IChatBotCommand command)
    {
        string commandType = command.GetType().Name;

        if (commandType.Length > 160 ||
            !CommandTypeNamePattern().IsMatch(commandType) ||
            commandType.EndsWith("Command", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "ChatBot command type names must be imperative contract names and must not use the Command suffix.",
                nameof(command));
        }

        return commandType;
    }

    private static string NormalizeCorrelationId(string? correlationId)
    {
        if (correlationId is null)
        {
            return ChatBotCorrelationId.New().Value;
        }

        if (ChatBotCorrelationId.TryParse(correlationId, out ChatBotCorrelationId parsed))
        {
            return parsed.Value;
        }

        throw new ArgumentException("Correlation identifiers must be ULIDs.", nameof(correlationId));
    }

    private static string? NormalizeTaskId(string? taskId)
    {
        if (taskId is null)
        {
            return null;
        }

        if (ChatBotTaskId.TryParse(taskId, out ChatBotTaskId parsed))
        {
            return parsed.Value;
        }

        throw new ArgumentException("Task identifiers must be ULIDs.", nameof(taskId));
    }

    [GeneratedRegex("^[A-Z][A-Za-z0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CommandTypeNamePattern();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:-]{0,255}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeProjectIdPattern();
}
