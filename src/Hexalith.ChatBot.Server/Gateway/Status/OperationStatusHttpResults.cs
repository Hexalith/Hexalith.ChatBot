using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.Server.Gateway.Status;

internal static class OperationStatusHttpResults
{
    public static IResult Ok(OperationStatusRecord record, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        return Results.Text(Newtonsoft.Json.JsonConvert.SerializeObject(ToWire(record, now ?? DateTimeOffset.UtcNow)),
            "application/json", statusCode: StatusCodes.Status200OK);
    }

    public static JsonElement ToJsonElement(OperationStatusRecord record, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        using JsonDocument document = JsonDocument.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(
            ToWire(record, now ?? DateTimeOffset.UtcNow)));
        return document.RootElement.Clone();
    }

    private static OperationStatus ToWire(OperationStatusRecord record, DateTimeOffset now)
    {
        bool knownCompletion = TryParse(record.CompletionStatus, out OperationCompletionStatus completion);
        bool knownAudit = TryParse(record.AuditStatus, out OperationAuditStatus audit);
        if (!knownAudit)
        {
            audit = OperationAuditStatus.Reconciling;
        }
        CommandSubmissionResponse? previous = record.PriorOutcome;
        bool knownReason = knownCompletion && knownAudit && OperationStatusUpdatePolicy.HasValidMetadata(record) &&
            KnownCode(record.ReasonCode) && Enum.IsDefined(record.LifecycleState) &&
            (record.ExecutionState is null || Enum.IsDefined(record.ExecutionState.Value)) &&
            (record.ProjectionState is null || Enum.IsDefined(record.ProjectionState.Value)) &&
            (record.FailureClassification is null || Enum.IsDefined(record.FailureClassification.Value)) &&
            (record.OperationalState is null || Enum.IsDefined(record.OperationalState.Value)) &&
            (record.LastTransition is null || (KnownCode(record.LastTransition.ReasonCode) &&
                Enum.IsDefined(record.LastTransition.State) && Enum.IsDefined(record.LastTransition.ProjectionState))) &&
            KnownOptionalCode(record.TerminalReason) &&
            KnownOptionalCode(record.FailureReasonCode) &&
            KnownOptionalCode(record.TerminalReasonCode) &&
            KnownOptionalCode(record.WorkflowLastFailureCode) &&
            (previous is null || (Enum.IsDefined(previous.LifecycleState) && KnownCode(CodeValue(previous.ReasonCode))));
        if (!knownReason)
        {
            completion = OperationCompletionStatus.Failed;
        }
        ChatBotMessageCatalogEntry entry = ChatBotMessageCatalog.Resolve(knownReason ? record.ReasonCode : null);
        ChatBotMessageCatalogEntry? previousEntry = knownReason && previous is not null
            ? ChatBotMessageCatalog.Resolve(CodeValue(previous.ReasonCode)) : null;
        List<ChatBotMessageNextAction> safeNextActions = knownReason
            ? (record.SafeNextActions ?? [])
                .Where(action => string.Equals(action, entry.NextAction, StringComparison.Ordinal))
                .Select(ParseAction)
                .Distinct()
                .ToList()
            : [ChatBotMessageNextAction.Dismiss];

        // The pure fold establishes only state eligibility. No canonical retry profile has been approved,
        // so the public boundary withholds both retry eligibility and the retry action for canonical records.
        bool retryEligible = knownReason && record.CanonicalRevision is null && !entry.IsTerminal &&
            safeNextActions.Contains(ChatBotMessageNextAction.RetryLater) &&
            record.NextRetryAt is { } due && due <= now &&
            record.RetryCount < record.MaxAttempts;
        if (record.CanonicalRevision is not null && !retryEligible && safeNextActions.Contains(ChatBotMessageNextAction.RetryLater))
        {
            safeNextActions = [ChatBotMessageNextAction.None];
        }

        RecoveryFailureClassificationState classification = knownReason
            ? DeriveFailureClassification(record, entry, retryEligible)
            : RecoveryFailureClassificationState.Failed;
        OperationalStatusIndicator operationalState = knownReason
            ? DeriveOperationalState(record, entry, retryEligible, classification)
            : OperationalStatusIndicator.Terminal;
        bool isTerminal = !knownReason
            || classification is RecoveryFailureClassificationState.Failed
                or RecoveryFailureClassificationState.Skipped
                or RecoveryFailureClassificationState.Terminal
            || (classification != RecoveryFailureClassificationState.Quarantined &&
                record.LifecycleState is LifecycleState.Rejected or LifecycleState.Failed or LifecycleState.Skipped or LifecycleState.Corrected);

        return new OperationStatus
        {
            OperationId = record.OperationId,
            CommandId = record.CommandId,
            CorrelationId = record.CorrelationId,
            LifecycleState = knownReason ? record.LifecycleState : LifecycleState.Failed,
            ReasonCode = knownReason ? ParseCode(record.ReasonCode) : ChatBotMessageCode.Generic_denial,
            RetryEligible = retryEligible,
            PriorOutcome = !knownReason || previous is null ? null : new PriorCommandOutcome
            {
                CommandId = previous.CommandId,
                CorrelationId = previous.CorrelationId,
                OperationId = OperationStatusRecord.OperationIdFor(previous),
                TaskId = string.IsNullOrWhiteSpace(previous.TaskId) ? null : previous.TaskId,
                LifecycleState = previous.LifecycleState,
                AcceptedAt = previous.AcceptedAt.ToUniversalTime(),
                ReasonCode = previous.ReasonCode,
                RetryEligible = previous.RetryEligible && previousEntry is { IsTerminal: false, NextAction: ChatBotMessageNextActions.RetryLater },
            },
            RetryCount = knownReason ? record.RetryCount : 0,
            CompletionStatus = completion,
            AuditStatus = audit,
            PartialOutputs = new OperationStatusPartialOutputs
            {
                AcceptedAt = record.AcceptedAt.ToUniversalTime(),
                CompletionStatus = completion,
                AuditStatus = audit,
            },
            SafeNextActions = safeNextActions,
            TerminalReason = knownReason ? ParseCodeOrNull(record.TerminalReason) : ChatBotMessageCode.Generic_denial,
            OperationClass = knownReason ? record.OperationClass : "command-execution",
            MaxAttempts = knownReason ? record.MaxAttempts : 1,
            NextRetryAt = knownReason ? record.NextRetryAt?.ToUniversalTime() : null,
            DuplicateSafetyNote = knownReason ? record.DuplicateSafetyNote : null,
            OwnerRole = knownReason ? record.OwnerRole : null,
            FailureReasonCode = knownReason ? ParseCodeOrNull(record.FailureReasonCode) : ChatBotMessageCode.Generic_denial,
            TerminalReasonCode = knownReason ? ParseCodeOrNull(record.TerminalReasonCode) : ChatBotMessageCode.Generic_denial,
            OriginalOperationId = knownReason ? record.OriginalOperationId : null,
            DuplicateAttemptCount = knownReason ? record.DuplicateAttemptCount : 0,
            WorkflowInstanceId = knownReason ? record.WorkflowInstanceId : null,
            WorkflowStatus = knownReason ? record.WorkflowStatus : null,
            WorkflowRetryCount = knownReason ? record.WorkflowRetryCount : 0,
            WorkflowLastFailureCode = knownReason ? ParseCodeOrNull(record.WorkflowLastFailureCode) : null,
            AcceptedAt = record.AcceptedAt.ToUniversalTime(),
            LastUpdatedAt = record.LastUpdatedAt.ToUniversalTime(),
            ExecutionState = knownReason && record.ExecutionState is { } execution ? Enum.Parse<CommandExecutionState>(execution.ToString()) : null,
            ProjectionState = knownReason && record.ProjectionState is { } projection ? Enum.Parse<CommandProjectionState>(projection.ToString()) : null,
            CanonicalRevision = knownReason ? record.CanonicalRevision : null,
            ExpectedRevision = knownReason ? record.ExpectedRevision : null,
            CommittedRevision = knownReason ? record.CommittedRevision : null,
            Origin = knownReason && record.Origin is { } origin && TryParse(origin, out SurfaceOrigin surface) ? surface : null,
            ResourceIds = knownReason ? record.ResourceIds : null,
            CreatedAt = knownReason ? record.CreatedAt?.ToUniversalTime() : null,
            EquivalenceVersion = knownReason && record.EquivalenceVersion == "v1" ? OperationStatusEquivalenceVersion.V1 : null,
            PredecessorOperationId = knownReason ? record.PredecessorOperationId : null,
            SuccessorOperationId = knownReason ? record.SuccessorOperationId : null,
            RetryProfileVersion = knownReason ? record.RetryProfileVersion : null,
            FailureClassification = classification,
            OperationalState = operationalState,
            IsTerminal = isTerminal,
            HasPartialOutputs = knownReason && record.PartialOutputCodes is { Length: > 0 },
            LastTransition = knownReason && record.LastTransition is { } fact && KnownCode(fact.ReasonCode) ? new CommandOperationTransition
            {
                Revision = fact.Revision,
                State = Enum.Parse<CommandExecutionState>(fact.State.ToString()),
                ProjectionState = Enum.Parse<CommandProjectionState>(fact.ProjectionState.ToString()),
                OccurredAt = fact.OccurredAt.ToUniversalTime(),
                ReasonCode = ParseCode(fact.ReasonCode),
                CorrelationId = fact.CorrelationId,
            } : null,
        };
    }

    private static ChatBotMessageCode ParseCode(string code)
        => TryParse(code, out ChatBotMessageCode value) ? value : ChatBotMessageCode.Generic_denial;

    private static string? CodeValue(ChatBotMessageCode code)
        => typeof(ChatBotMessageCode).GetField(code.ToString())?.GetCustomAttribute<EnumMemberAttribute>()?.Value;

    private static ChatBotMessageNextAction ParseAction(string code)
        => TryParse(code, out ChatBotMessageNextAction value) ? value : ChatBotMessageNextAction.Dismiss;

    private static ChatBotMessageCode? ParseCodeOrNull(string? code)
        => string.IsNullOrWhiteSpace(code) ? null : ParseCode(code);

    private static bool KnownOptionalCode(string? code)
        => string.IsNullOrWhiteSpace(code) || KnownCode(code);

    private static bool KnownCode(string? code)
        => code != ChatBotMessageCodes.GenericDenial && ChatBotMessageCatalog.IsKnown(code);

    private static RecoveryFailureClassificationState DeriveFailureClassification(
        OperationStatusRecord record,
        ChatBotMessageCatalogEntry entry,
        bool retryEligible)
    {
        if (record.FailureClassification is { } explicitState)
        {
            return Enum.Parse<RecoveryFailureClassificationState>(explicitState.ToString());
        }

        if (record.LifecycleState == LifecycleState.Skipped ||
            record.ReasonCode is ChatBotMessageCodes.DuplicateSuppressed or ChatBotMessageCodes.MailboxOutOfScopeSkipped or ChatBotMessageCodes.AssociationSkipped)
        {
            return RecoveryFailureClassificationState.Skipped;
        }

        if (record.ReasonCode is ChatBotMessageCodes.WorkflowPoisonQuarantined or ChatBotMessageCodes.MailboxSourceQuarantined
            or ChatBotMessageCodes.ServiceClientQuarantined or ChatBotMessageCodes.AiActorQuarantined
            or ChatBotMessageCodes.CommandCapabilityQuarantined or ChatBotMessageCodes.OutboundChannelQuarantined)
        {
            return RecoveryFailureClassificationState.Quarantined;
        }

        if (record.LifecycleState is LifecycleState.NeedsReview or LifecycleState.Deferred)
        {
            return RecoveryFailureClassificationState.Review;
        }

        bool exhausted = record.LifecycleState == LifecycleState.Failed
            || record.ReasonCode == ChatBotMessageCodes.RetryExhausted
            || (!retryEligible && record.MaxAttempts > 0 && record.RetryCount >= record.MaxAttempts && entry.State == "retryable");
        if (exhausted || entry.State == "failed")
        {
            return RecoveryFailureClassificationState.Failed;
        }

        if (retryEligible || entry.State == "retryable")
        {
            return RecoveryFailureClassificationState.Retryable;
        }

        if (record.LifecycleState is LifecycleState.Rejected or LifecycleState.Corrected || entry.IsTerminal)
        {
            return RecoveryFailureClassificationState.Terminal;
        }

        return RecoveryFailureClassificationState.Pending;
    }

    private static OperationalStatusIndicator DeriveOperationalState(
        OperationStatusRecord record,
        ChatBotMessageCatalogEntry entry,
        bool retryEligible,
        RecoveryFailureClassificationState classification)
    {
        if (record.OperationalState is { } explicitState)
        {
            return Enum.Parse<OperationalStatusIndicator>(explicitState.ToString());
        }

        if (record.ReasonCode is ChatBotMessageCodes.AssociationEvidenceExpired or ChatBotMessageCodes.AssociationStaleEvidence
            or ChatBotMessageCodes.AssociationCorrectionStaleEvidence or ChatBotMessageCodes.AssociationCorrectionStaleSourceVersion
            or ChatBotMessageCodes.AssociationCorrectionPropagationDelayed or ChatBotMessageCodes.VectorReindexSloExceeded
            || record.ProjectionState == Hexalith.ChatBot.Contracts.Enums.CommandProjectionState.ProjectionLagging)
        {
            return OperationalStatusIndicator.Stale;
        }

        if (classification == RecoveryFailureClassificationState.Quarantined ||
            record.ReasonCode is ChatBotMessageCodes.WorkflowPoisonQuarantined or ChatBotMessageCodes.MailboxSourceQuarantined)
        {
            return OperationalStatusIndicator.Blocked;
        }

        if (classification is RecoveryFailureClassificationState.Failed
                or RecoveryFailureClassificationState.Skipped
                or RecoveryFailureClassificationState.Terminal)
        {
            return OperationalStatusIndicator.Terminal;
        }

        if (entry.State is "blocked" or "denied" or "degraded")
        {
            return OperationalStatusIndicator.Blocked;
        }

        if (retryEligible || entry.State is "waiting" or "retryable" ||
            record.ProjectionState == Hexalith.ChatBot.Contracts.Enums.CommandProjectionState.ProjectionPending ||
            record.CompletionStatus == OperationStatusRecord.AcceptedProjectionPending)
        {
            return OperationalStatusIndicator.Waiting;
        }

        if (entry.IsTerminal || record.LifecycleState is LifecycleState.Rejected or LifecycleState.Failed or LifecycleState.Skipped or LifecycleState.Corrected)
        {
            return OperationalStatusIndicator.Terminal;
        }

        return OperationalStatusIndicator.Ready;
    }

    private static bool TryParse<T>(string code, out T value) where T : struct, Enum
    {
        foreach (T candidate in Enum.GetValues<T>())
        {
            FieldInfo field = typeof(T).GetField(candidate.ToString())!;
            if (string.Equals(field.GetCustomAttribute<EnumMemberAttribute>()?.Value, code, StringComparison.Ordinal))
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }
}
