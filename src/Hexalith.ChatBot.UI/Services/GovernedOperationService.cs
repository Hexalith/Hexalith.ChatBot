using System.Reflection;
using System.Runtime.Serialization;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.UI.State.GovernedOperations;

namespace Hexalith.ChatBot.UI.Services;

/// <summary>
/// The UI's single seam onto the governed command spine. It submits the trivial <see cref="RecordGovernedNote"/>
/// command and reads the resulting operation status <b>only</b> through <see cref="IChatBotClient"/>, declaring
/// the <see cref="ChatBotSurfaceOrigin.Ui"/> surface origin at the boundary. It never touches Server internals,
/// the gateway stages, or the audit/idempotency seams — those are encapsulated behind the client facade.
/// </summary>
public sealed class GovernedOperationService(IChatBotClient client)
{
    private readonly IChatBotClient _client = client ?? throw new ArgumentNullException(nameof(client));

    /// <summary>Reads one operation through the generated status transport within the UI read budget.</summary>
    /// <param name="operationId">The operation identifier supplied by the detail route.</param>
    /// <param name="cancellationToken">Cancels the read when its route context changes.</param>
    /// <returns>Safe metadata, or null when the operation cannot be disclosed.</returns>
    internal async Task<GovernedOperationDetailModel?> GetOperationDetailAsync(
        string operationId, CancellationToken cancellationToken)
    {
        if (!ChatBotIdentity.IsValidUlid(operationId))
        {
            throw new ArgumentException("Operation identifiers must be ULIDs.", nameof(operationId));
        }

        using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(2));
        OperationStatus status;
        try
        {
            // WaitAsync bounds the UI even if a transport does not honor its cancellation token.
            status = await _client.GetOperationStatusAsync(operationId, cancellationToken: budget.Token)
                .WaitAsync(budget.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The operation status read exceeded the UI budget.");
        }
        catch (HexalithChatBotApiException exception) when (exception.StatusCode is 401 or 403 or 404)
        {
            // Do not distinguish unauthorized, cross-tenant and missing operations or surface a problem body.
            return null;
        }

        if (!string.Equals(operationId, status.OperationId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        bool isCanonical = status.CanonicalRevision is not null;
        // The canonical wire count excludes the first attempt. Legacy counts describe a different lifecycle.
        int? attempt = isCanonical && status.RetryCount >= 0 && status.RetryCount < status.MaxAttempts
            ? status.RetryCount + 1
            : null;
        return new GovernedOperationDetailModel(
            status.OperationId, status.CommandId, status.CorrelationId, status.ExecutionState,
            status.ProjectionState, !isCanonical && Enum.IsDefined(status.CompletionStatus) ? status.CompletionStatus : null,
            WireValue(status.Origin), status.CanonicalRevision, status.CommittedRevision,
            ReasonCode(status.ReasonCode), status.RetryCount, attempt, status.MaxAttempts,
            isCanonical ? status.RetryEligible : null, status.HasPartialOutputs,
            status.PriorOutcome is { } prior ? new GovernedOperationPriorOutcomeModel(
                prior.OperationId, prior.CommandId, prior.CorrelationId, WireValue<Client.Generated.LifecycleState>(prior.LifecycleState) ?? string.Empty,
                ReasonCode(prior.ReasonCode)) : null,
            WireValue(status.TerminalReason),
            // RetryLater may be returned by a legacy workflow. It is not a permitted recovery action here.
            [.. status.SafeNextActions.Where(static action => action != ChatBotMessageNextAction.RetryLater && Enum.IsDefined(action)).Distinct()],
            PredecessorOperationId: status.PredecessorOperationId,
            SuccessorOperationId: status.SuccessorOperationId,
            RetryProfileVersion: status.RetryProfileVersion,
            FailureClassification: WireValue(status.FailureClassification),
            OperationalState: WireValue(status.OperationalState),
            IsTerminal: status.IsTerminal,
            OwnerRole: status.OwnerRole);
    }

    private static string ReasonCode(ChatBotMessageCode code) => WireValue<ChatBotMessageCode>(code) ?? ChatBotMessageCodes.GenericDenial;

    private static string? WireValue<T>(T? value) where T : struct, Enum
        => value is { } member
            ? typeof(T).GetField(member.ToString())?.GetCustomAttribute<EnumMemberAttribute>()?.Value
            : null;

    /// <summary>
    /// Submits a governed note through the spine and reads back its metadata-only outcome.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The metadata-only operation outcome.</returns>
    public async Task<OperationOutcome> SubmitGovernedNoteAsync(CancellationToken cancellationToken = default)
    {
        RecordGovernedNote command = new(GovernedNoteId.New().Value);

        CommandSubmissionResponse response = await _client
            .SubmitAsync(command, origin: ChatBotSurfaceOrigin.Ui, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // Preserve the accepted lifetime identity. Only historical receipts lack OperationId.
        string operationId = string.IsNullOrWhiteSpace(response.OperationId)
            ? string.IsNullOrWhiteSpace(response.TaskId) ? response.CommandId : response.TaskId
            : response.OperationId;
        // One governed submission keeps one correlation identity across its submission, status and audit reads.
        OperationStatus status = await _client
            .GetOperationStatusAsync(operationId, correlationId: response.CorrelationId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // Audit history is a REAL tenant-scoped, redacted, metadata-only read of the operation's post-commit
        // audit envelope summary through the spine (Story 1.9 M3) — not a client-side fabrication. The richer
        // governed audit-query/investigation surface is deferred (Epic 9 / Story 9.3).
        OperationAuditHistory auditHistory = await _client
            .GetOperationAuditHistoryAsync(operationId, correlationId: response.CorrelationId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return new OperationOutcome(
            operationId,
            response.CommandId,
            response.CorrelationId,
            status.LifecycleState.ToString(),
            status.CompletionStatus.ToString(),
            status.AuditStatus.ToString(),
            [.. status.SafeNextActions.Select(static action => action.ToString())],
            new OperationAuditHistoryModel(
                auditHistory.AuditStatus,
                [.. auditHistory.Entries.Select(static entry => new OperationAuditEntryModel(
                    entry.Phase, entry.Decision, entry.Outcome, entry.SurfaceOrigin, entry.CorrelationId))]),
            status.RetryCount,
            status.OperationClass,
            status.OwnerRole,
            status.DuplicateSafetyNote);
    }
}
