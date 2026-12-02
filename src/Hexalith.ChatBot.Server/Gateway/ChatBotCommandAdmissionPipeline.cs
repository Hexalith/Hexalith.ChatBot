using System.Text.Json;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.EventStore.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Gateway;

internal sealed class ChatBotCommandAdmissionPipeline(
    IAuthenticationStage authentication,
    ITenantBindingStage tenantBinding,
    IAuthorizationStage authorization,
    IRiskClassifier riskClassifier,
    IApprovalGate approvalGate,
    IIdempotencyStore idempotencyStore,
    IAuditWriter auditWriter,
    IAuditReplayIntentQueue replayIntentQueue,
    IOperatorAlertSink operatorAlertSink,
    IOperationStatusStore operationStatusStore,
    ISystemClock clock,
    ILifecycleTransitionGuard lifecycleTransitionGuard,
    ISpineCommandAllowlist commandAllowlist,
    ChatBotRequestAuthorizer requestAuthorizer,
    IChatBotMetrics? metrics = null,
    IAuthorizationFailureCounter? authorizationFailureCounter = null,
    IChatBotAdmissionEvidenceValidator? admissionEvidence = null,
    ChatBotCommandAdmissionCatalog? admissionCatalog = null)
{
    /// <summary>Revalidates retained owner bounds immediately before SDK admission effects.</summary>
    public bool IsCurrent(ChatBotAuthorityPrincipal principal) => requestAuthorizer.IsCurrent(principal);

    /// <summary>The mounted SDK admission hook cannot co-commit owner state and canonical evidence.</summary>
    internal static string RefuseUnavailableOwnerTransaction(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ChatBotMessageCodes.CanonicalExecutionUnavailable;
    }

    /// <summary>Records the same safe authorization denial after admission as before admission.</summary>
    public ValueTask<ChatBotCommandAdmissionDecision> RejectAuthorityLapseAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        => DenyAsync(context.Submission, context.TenantBinding.TenantId, context.Actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken);

    private readonly IChatBotAdmissionEvidenceValidator _admissionEvidence = admissionEvidence ?? new ChatBotAdmissionEvidenceValidator();
    private readonly ChatBotCommandAdmissionCatalog _admissionCatalog = admissionCatalog ?? new();

    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;
    private static readonly JsonSerializerOptions ExecutorTerminalJson = new(JsonSerializerDefaults.Web);

    /// <summary>Audits a denied SDK transport binding without admitting caller-controlled envelope authority.</summary>
    public ValueTask<ChatBotCommandAdmissionDecision> RejectTransportAsync(CommandEnvelope command, ChatBotRequestContext? context, string reasonCode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ChatBotCommandSubmission metadata = new(context?.Principal ?? new System.Security.Claims.ClaimsPrincipal(),
            new CommandSubmissionRequest { CommandId = AuditMetadata.SafeOptionalToken(command.MessageId) ?? "unavailable", CommandType = AuditMetadata.SafeCommandName(command.CommandType) },
            AuditMetadata.SafeOptionalToken(command.CorrelationId) ?? "unavailable", AuditMetadata.SafeOptionalToken(command.Extensions?.GetValueOrDefault("taskId")), context?.Origin ?? ChatBotSurfaceOrigin.Api);
        return DenyAsync(metadata, context?.TenantId ?? "unavailable", context?.SubjectId ?? "anonymous", reasonCode, cancellationToken);
    }

    /// <summary>Rechecks the common commit boundary for an integrity-protected, already-admitted envelope without repeating admission or dispatch.</summary>
    public async ValueTask<string?> RevalidateMarkedCommitAsync(CommandEnvelope command, ChatBotRequestContext issuer, CancellationToken cancellationToken)
    {
        ChatBotAdmissionProfile? profile = _admissionCatalog.Find(command.CommandType);
        if (profile is null) { return ChatBotAuthorizationReasonCodes.CommandNotAllowlisted; }
        if (ChatBotCommandAdmissionCatalog.IsExecutorTerminalCommand(command.CommandType))
        {
            return RefuseMarkedExecutorTerminal(command, cancellationToken);
        }

        // A marked envelope proves transport integrity only; an absent or unparseable payload is a contract failure,
        // never an unhandled exception escaping the SDK /process boundary.
        if (command.Payload is not { Length: > 0 })
        {
            return ChatBotMessageCodes.CommandContractInvalid;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(command.Payload);
        }
        catch (JsonException)
        {
            return ChatBotMessageCodes.CommandContractInvalid;
        }

        using JsonDocument parsed = document;
        ChatBotCommandSubmission submission = new(issuer.Principal, new CommandSubmissionRequest
        {
            CommandId = command.MessageId, CommandType = command.CommandType, Command = document.RootElement.Clone(),
        }, command.CorrelationId, null, issuer.Origin);
        ChatBotGatewayContext context = new(submission,
            new(issuer.SubjectId, issuer.Principal, issuer.ActorClass, issuer.ServiceClientId, issuer), new(issuer.TenantId!));
        context.SelectAdmissionProfile(profile.Value);
        string? operationFailure = await _admissionEvidence.ValidateOperationAsync(context, cancellationToken).ConfigureAwait(false);
        return operationFailure ?? await _admissionEvidence.ValidateAtomicParticipationAsync(context, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Validates an integrity-protected executor snapshot for safe refusal, never for owner admission.</summary>
    internal static string RefuseMarkedExecutorTerminal(CommandEnvelope command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (command.Payload is not { Length: > 0 })
        {
            return ChatBotMessageCodes.CommandContractInvalid;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(command.Payload);
            return ValidateExecutorTerminalSnapshot(command.CommandType, document.RootElement)
                ?? RefuseUnavailableOwnerTransaction(cancellationToken);
        }
        catch (JsonException)
        {
            return ChatBotMessageCodes.CommandContractInvalid;
        }
    }

    private static string? ValidateExecutorTerminalSnapshot(string commandType, JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object)
        {
            return ChatBotMessageCodes.CommandContractInvalid;
        }

        try
        {
            return ValidateExecutorTerminalPayload(commandType, payload);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            // A snapshot that cannot bind to its declared terminal command is malformed, not an unhandled host failure.
            return ChatBotMessageCodes.CommandContractInvalid;
        }
    }

    private static string? ValidateExecutorTerminalPayload(string commandType, JsonElement payload)
    {
        if (string.Equals(commandType, nameof(CompleteLowRiskAiAssistance), StringComparison.Ordinal))
        {
            CompleteLowRiskAiAssistance? command = payload.Deserialize<CompleteLowRiskAiAssistance>(ExecutorTerminalJson);
            if (command is null ||
                command.Execution is null ||
                command.Record is null ||
                !AuditMetadata.IsSafeStableIdentifier(command.ConversationId) ||
                !AuditMetadata.IsSafeStableIdentifier(command.CompletionId) ||
                !AuditMetadata.IsSafeStableIdentifier(command.Execution.ProjectId) ||
                !AuditMetadata.IsSafeStableIdentifier(command.Execution.ProposalId) ||
                !AuditMetadata.IsSafeStableIdentifier(command.Execution.ExecutionId) ||
                !AuditMetadata.IsSafeStableIdentifier(command.Execution.CorrelationId) ||
                command.Execution.ExpectedProposalSourceVersion <= 0 ||
                !string.Equals(command.Record.ExecutionId, command.Execution.ExecutionId, StringComparison.Ordinal) ||
                !string.Equals(command.Record.ProposalId, command.Execution.ProposalId, StringComparison.Ordinal) ||
                !string.Equals(command.Record.CorrelationId, command.Execution.CorrelationId, StringComparison.Ordinal))
            {
                return ChatBotMessageCodes.CommandContractInvalid;
            }

            return null;
        }

        if (string.Equals(commandType, nameof(CompleteAiResponseGenerationCancellation), StringComparison.Ordinal))
        {
            CompleteAiResponseGenerationCancellation? command = payload.Deserialize<CompleteAiResponseGenerationCancellation>(ExecutorTerminalJson);
            if (command is null ||
                !AuditMetadata.IsSafeStableIdentifier(command.ProjectId) ||
                !AuditMetadata.IsSafeStableIdentifier(command.ConversationId) ||
                !AuditMetadata.IsSafeStableIdentifier(command.ResponseId) ||
                !AuditMetadata.IsSafeStableIdentifier(command.GenerationId) ||
                !AuditMetadata.IsSafeStableIdentifier(command.CancellationId) ||
                !AuditMetadata.IsSafeStableIdentifier(command.CorrelationId) ||
                !AuditMetadata.IsSafeStableIdentifier(command.CompletionId))
            {
                return ChatBotMessageCodes.CommandContractInvalid;
            }

            return null;
        }

        return ChatBotAuthorizationReasonCodes.CommandNotAllowlisted;
    }

    public async ValueTask<ChatBotCommandAdmissionDecision> AdmitAsync(
        ChatBotCommandSubmission submission,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(submission);
        ChatBotAuthenticationResult authenticationResult = await authentication
            .AuthenticateAsync(submission, cancellationToken)
            .ConfigureAwait(false);
        if (!authenticationResult.IsAuthenticated)
        {
            return await DenyAsync(
                submission,
                "unavailable",
                "anonymous",
                authenticationResult.ReasonCode,
                cancellationToken)
                .ConfigureAwait(false);
        }

        ChatBotAuthenticatedActor actor = authenticationResult.Actor!;
        ChatBotTenantBindingResult bindingResult = await tenantBinding
            .BindTenantAsync(submission, actor, cancellationToken)
            .ConfigureAwait(false);
        if (!bindingResult.IsBound)
        {
            if (IsMailboxIntake(submission) &&
                string.Equals(bindingResult.ReasonCode, ChatBotAuthorizationReasonCodes.TenantMissing, StringComparison.Ordinal))
            {
                await QueueUnresolvedMailboxScopeAsync(submission, actor, bindingResult.ReasonCode, cancellationToken)
                    .ConfigureAwait(false);
            }

            return await DenyAsync(
                submission,
                bindingResult.Binding?.TenantId ?? "unavailable",
                actor.ActorId,
                bindingResult.ReasonCode,
                cancellationToken)
                .ConfigureAwait(false);
        }

        ChatBotTenantBinding binding = bindingResult.Binding!;
        ChatBotRequestContext? trusted = actor.RequestContext;
        if (trusted is null && !ChatBotRequestContextResolver.TryResolve(actor.Principal, submission.Origin, out trusted, out _))
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
        }

        if (trusted?.TenantId != binding.TenantId || trusted.SubjectId != actor.ActorId || trusted.Origin != submission.Origin)
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
        }

        if (!requestAuthorizer.IsKnownOperation(submission.Request.CommandType ?? string.Empty, false))
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId,
                ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, cancellationToken).ConfigureAwait(false);
        }

        ChatBotAuthorityDecision authority = await requestAuthorizer.AuthorizeAsync(trusted, submission.Request.CommandType ?? string.Empty, false, submission.Request.Command, cancellationToken, fallbackAggregateId: submission.Request.CommandId ?? string.Empty).ConfigureAwait(false);
        if (!authority.IsAllowed)
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId, authority.ReasonCode, cancellationToken).ConfigureAwait(false);
        }

        actor = actor with { Principal = authority.Principal!, RequestContext = trusted };
        ChatBotAuthorizationResult authorizationResult = await authorization
            .AuthorizeAsync(submission, actor, binding, cancellationToken)
            .ConfigureAwait(false);
        if (!authorizationResult.IsAllowed)
        {
            return await DenyAsync(
                submission,
                binding.TenantId,
                actor.ActorId,
                authorizationResult.ReasonCode,
                cancellationToken)
                .ConfigureAwait(false);
        }

        if (!commandAllowlist.IsAllowed(submission.Request.CommandType))
        {
            // The shared denial path keeps an audit-store outage typed (dependency degraded) instead of escaping.
            return await DenyAsync(submission, binding.TenantId, actor.ActorId,
                ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, cancellationToken).ConfigureAwait(false);
        }

        if (TenantPolicyPersistenceGate.Denies(submission.Request.CommandType))
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId,
                ChatBotRefusalReasonCodes.PolicySnapshotUnavailable, cancellationToken).ConfigureAwait(false);
        }

        ChatBotAdmissionProfile? profile = _admissionCatalog.Find(submission.Request.CommandType);
        if (profile is null)
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId,
                ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, cancellationToken).ConfigureAwait(false);
        }

        ChatBotGatewayContext context = new(submission, actor, binding, authorizationResult.ServiceClientGrantEvidence, authority.EvidenceReferences);
        context.SelectAdmissionProfile(profile.Value);
        string? operationFailure = await _admissionEvidence.ValidateOperationAsync(context, cancellationToken).ConfigureAwait(false);
        if (operationFailure is not null)
        {
            return ChatBotCommandAdmissionDecision.Rejected(operationFailure, submission.CorrelationId, submission.TaskId);
        }

        if (ChatBotCommandAdmissionCatalog.RequiresClassification(submission.Request.CommandType))
        {
            ChatBotRiskClassification classification;
            try
            {
                classification = await riskClassifier.ClassifyAsync(context, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return ChatBotCommandAdmissionDecision.Rejected(ChatBotMessageCodes.ClassifierIndeterminate, submission.CorrelationId, submission.TaskId);
            }
            if (classification is not null) { context.SetRiskClassification(classification); }
            // A missing or structurally malformed output is checked first: a rejection flag on an output that cannot be
            // trusted must not mask the terminal classifier-indeterminate outcome.
            if (classification?.Record is not { } record || !Enum.IsDefined(record.RiskClass) || record.RiskActionClasses is null ||
                record.InputTuple is null || record.RiskActionClasses.Any(value => !Enum.IsDefined(value)))
            {
                return ChatBotCommandAdmissionDecision.Rejected(ChatBotMessageCodes.ClassifierIndeterminate, submission.CorrelationId, submission.TaskId);
            }
            // A well-formed unsupported-command rejection keeps the classifier's own precedence over its indeterminate
            // flag (its reason is the unsupported action) and stays the blocked-action refusal.
            if (record.Rejected)
            {
                return ChatBotCommandAdmissionDecision.Rejected(ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, submission.CorrelationId, submission.TaskId);
            }
            if (classification.RejectionReasonCode == ChatBotMessageCodes.ClassifierIndeterminate || record.IndeterminateReason is not null)
            {
                return ChatBotCommandAdmissionDecision.Rejected(ChatBotMessageCodes.ClassifierIndeterminate, submission.CorrelationId, submission.TaskId);
            }
            if (classification.Rejected)
            {
                return ChatBotCommandAdmissionDecision.Rejected(ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, submission.CorrelationId, submission.TaskId);
            }
            string? classificationFailure = await _admissionEvidence.ValidateClassificationAsync(context, cancellationToken).ConfigureAwait(false);
            if (classificationFailure is not null)
            {
                return ChatBotCommandAdmissionDecision.Rejected(classificationFailure, submission.CorrelationId, submission.TaskId);
            }
        }

        if (profile is ChatBotAdmissionProfile.AiRead or ChatBotAdmissionProfile.AiEffect or ChatBotAdmissionProfile.HumanEffect)
        {
            ChatBotApprovalResult? approval = await approvalGate.EvaluateAsync(context, cancellationToken).ConfigureAwait(false);
            if (approval is null || !Enum.IsDefined(approval.Kind))
            {
                // An absent or undeclared approval disposition never admits work.
                return ChatBotCommandAdmissionDecision.Rejected(ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, submission.CorrelationId, submission.TaskId);
            }
            context.SetApprovalResult(approval);
            if (approval.Kind is ChatBotApprovalResultKind.RoutedToApproval)
            {
                return ChatBotCommandAdmissionDecision.Rejected(ChatBotMessageCodes.ApprovalRequired, submission.CorrelationId, submission.TaskId);
            }
            if (approval.Kind is ChatBotApprovalResultKind.Blocked)
            {
                // Keep the typed terminal outcome of an unreadable or unclassifiable command; other blocks stay denials.
                string blockedReason = approval.ReasonCode is ChatBotMessageCodes.ClassifierIndeterminate or ChatBotMessageCodes.CommandContractInvalid
                    ? approval.ReasonCode
                    : ChatBotAuthorizationReasonCodes.CommandNotAllowlisted;
                return ChatBotCommandAdmissionDecision.Rejected(blockedReason, submission.CorrelationId, submission.TaskId);
            }
        }

        string? profileFailure = await _admissionEvidence.ValidateProfileAsync(context, cancellationToken).ConfigureAwait(false);
        if (profileFailure is not null)
        {
            return ChatBotCommandAdmissionDecision.Rejected(profileFailure, submission.CorrelationId, submission.TaskId);
        }
        if (!authority.Principal!.IsCurrent(clock.UtcNow))
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
        }

        context.SetAdmissionEnvelope(AuditEnvelopeFactory.PreCommit(context, new LifecycleTransitionDefinition("Received", "Admitted"), clock.UtcNow));
        string? atomicFailure = await _admissionEvidence.ValidateAtomicParticipationAsync(context, cancellationToken).ConfigureAwait(false);
        if (atomicFailure is not null)
        {
            return ChatBotCommandAdmissionDecision.Rejected(atomicFailure, submission.CorrelationId, submission.TaskId);
        }

        // Canonical execution stays closed while A6/A13 owner/protection acceptance is open, whatever evidence
        // validator is registered (including synthetic or Story 13.2 acceptance validators). Nothing is reserved.
        if (submission.Request.Concurrency is not null)
        {
            return ChatBotCommandAdmissionDecision.Rejected(ChatBotMessageCodes.CanonicalExecutionUnavailable, submission.CorrelationId, submission.TaskId);
        }

        // Read-only legacy collision protection precedes reservation and pre-commit audit. This is not
        // an atomic owner reservation and cannot enable canonical execution while A6/A13 remain open.
        string occupiedConflictCode = CoarseIdempotencyComposer.OperationClassFor(context).ConflictCode;
        bool canonicalOccupant;
        try
        {
            OperationStatusRecord? occupied = await operationStatusStore.TryGetAsync(binding.TenantId,
                submission.Request.CommandId ?? string.Empty, cancellationToken).ConfigureAwait(false);
            if (occupied is not null && !string.Equals(occupied.CommandId, submission.Request.CommandId, StringComparison.Ordinal))
            {
                return ChatBotCommandAdmissionDecision.Rejected(occupiedConflictCode, submission.CorrelationId, submission.TaskId);
            }

            // Only legacy requests reach this point, so a canonical fold under the same CommandId still refuses any
            // fresh reservation below; an exact legacy duplicate keeps its effect-free replay.
            canonicalOccupant = occupied?.CanonicalRevision is not null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Lookup failure (including a dependency-cancelled read) has no reservation or effect to release.
            return ChatBotCommandAdmissionDecision.Rejected("idempotency_outcome_unavailable", submission.CorrelationId, submission.TaskId);
        }
        if (!authority.Principal!.IsCurrent(clock.UtcNow))
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
        }

        CoarseIdempotencyDecision idempotencyDecision = await idempotencyStore
            .RecordAdmissionAsync(context, cancellationToken)
            .ConfigureAwait(false);
        if (!authority.Principal!.IsCurrent(clock.UtcNow) && idempotencyDecision.Kind != CoarseIdempotencyDecisionKind.Proceed)
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            if (idempotencyDecision.Kind == CoarseIdempotencyDecisionKind.RecoveryPending &&
                idempotencyStore is DaprCoarseIdempotencyStore daprStore)
            {
                idempotencyDecision = await RestoreQueuedOutcomeAsync(
                    daprStore, context, binding.TenantId, idempotencyDecision, cancellationToken).ConfigureAwait(false);
            }

            if (idempotencyDecision.Kind == CoarseIdempotencyDecisionKind.ReplayPriorOutcome)
            {
                RequireCurrentAuthority(context);
                await RecordDuplicateReplaySideEffectsAsync(context, idempotencyDecision, cancellationToken)
                    .ConfigureAwait(false);
                RequireCurrentAuthority(context);
                return ChatBotCommandAdmissionDecision.ReplayPriorOutcome(idempotencyDecision.PriorOutcome!);
            }
        }
        catch (ChatBotAuthorityLapsedException)
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
        }

        if (idempotencyDecision.Kind == CoarseIdempotencyDecisionKind.Conflict)
        {
            return ChatBotCommandAdmissionDecision.Rejected(
                CoarseIdempotencyOperationClass.ConflictCodeFor(idempotencyDecision.Metadata.OperationClass),
                submission.CorrelationId,
                submission.TaskId);
        }

        if (idempotencyDecision.Kind == CoarseIdempotencyDecisionKind.RecoveryPending)
        {
            return ChatBotCommandAdmissionDecision.Rejected(
                "idempotency_outcome_unavailable",
                submission.CorrelationId,
                submission.TaskId);
        }

        string exceptionReason = "idempotency_outcome_unavailable";
        try
        {
            if (canonicalOccupant)
            {
                await AbortSafelyAsync(idempotencyDecision.Metadata, cancellationToken).ConfigureAwait(false);
                return ChatBotCommandAdmissionDecision.Rejected(occupiedConflictCode, submission.CorrelationId, submission.TaskId);
            }

            if (!authority.Principal!.IsCurrent(clock.UtcNow))
            {
                await AbortSafelyAsync(idempotencyDecision.Metadata, cancellationToken).ConfigureAwait(false);
                return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
            }

            LifecycleTransitionValidation lifecycleTransition = lifecycleTransitionGuard.ValidateCommandSubmission(context);
            if (!lifecycleTransition.IsValid)
            {
                AuditEnvelope rejectionEnvelope = AuditEnvelopeFactory.RejectedLifecycleTransition(context, lifecycleTransition, clock.UtcNow);
                exceptionReason = AuditFailureReasonCodes.AuditUnavailable;
                AuditWriteResult rejectionAudit = await auditWriter.RecordPreCommitAsync(rejectionEnvelope, cancellationToken).ConfigureAwait(false);
                if (!rejectionAudit.Succeeded)
                {
                    await QueuePreCommitReplayAsync(
                        rejectionEnvelope,
                        rejectionAudit.ReasonCode,
                        cancellationToken)
                        .ConfigureAwait(false);
                    await AlertAsync(OperatorAlertKind.AuditUnavailable, rejectionEnvelope, rejectionAudit.ReasonCode, cancellationToken)
                        .ConfigureAwait(false);

                    await AbortSafelyAsync(idempotencyDecision.Metadata, cancellationToken).ConfigureAwait(false);

                    return ChatBotCommandAdmissionDecision.Rejected(
                        AuditFailureReasonCodes.AuditUnavailable,
                        submission.CorrelationId,
                        submission.TaskId);
                }

                await AbortSafelyAsync(idempotencyDecision.Metadata, cancellationToken).ConfigureAwait(false);

                return ChatBotCommandAdmissionDecision.Rejected(
                    LifecycleTransitionReasonCodes.InvalidTransition,
                    submission.CorrelationId,
                    submission.TaskId);
            }

            AuditEnvelope preCommitEnvelope = AuditEnvelopeFactory.PreCommit(context, lifecycleTransition.Transition, clock.UtcNow);
            exceptionReason = AuditFailureReasonCodes.AuditUnavailable;
            AuditWriteResult preCommitAudit = await auditWriter.RecordPreCommitAsync(preCommitEnvelope, cancellationToken).ConfigureAwait(false);
            if (!preCommitAudit.Succeeded)
            {
                await QueuePreCommitReplayAsync(
                    preCommitEnvelope,
                    preCommitAudit.ReasonCode,
                    cancellationToken)
                    .ConfigureAwait(false);
                await AlertAsync(OperatorAlertKind.AuditUnavailable, preCommitEnvelope, preCommitAudit.ReasonCode, cancellationToken)
                    .ConfigureAwait(false);

                await AbortSafelyAsync(idempotencyDecision.Metadata, cancellationToken).ConfigureAwait(false);

                return ChatBotCommandAdmissionDecision.Rejected(
                    AuditFailureReasonCodes.AuditUnavailable,
                    submission.CorrelationId,
                    submission.TaskId);
            }

            if (!authority.Principal!.IsCurrent(clock.UtcNow))
            {
                await AbortSafelyAsync(idempotencyDecision.Metadata, cancellationToken).ConfigureAwait(false);
                return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
            }

            return ChatBotCommandAdmissionDecision.Accepted(context, idempotencyDecision.Metadata, lifecycleTransition.Transition);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A dependency-owned cancellation (for example an audit-store timeout) while the caller is still live is a
            // dependency failure: release the reservation instead of stranding it behind an untyped propagation.
            await AbortSafelyAsync(idempotencyDecision.Metadata, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return ChatBotCommandAdmissionDecision.Rejected(exceptionReason, submission.CorrelationId, submission.TaskId);
        }
    }

    private async ValueTask AbortSafelyAsync(CoarseIdempotencyMetadata metadata, CancellationToken cancellationToken)
    {
        try
        {
            await idempotencyStore.AbortAdmissionAsync(metadata, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A failed durable cleanup, including a dependency-owned cancellation, retains its abort fence or bounded
            // pre-dispatch lease.
        }
    }

    private async ValueTask RecordDuplicateReplaySideEffectsAsync(
        ChatBotGatewayContext context,
        CoarseIdempotencyDecision idempotencyDecision,
        CancellationToken cancellationToken)
    {
        RequireCurrentAuthority(context);
        CommandSubmissionResponse priorOutcome = idempotencyDecision.PriorOutcome!;

        if (string.Equals(idempotencyDecision.Metadata.OperationClass, CoarseIdempotencyOperationClass.MessageIntake.Code, StringComparison.Ordinal))
        {
            LifecycleTransitionValidation skipTransition = lifecycleTransitionGuard
                .ResolveSkipTransition(LifecycleSkipTrigger.DuplicateSuppression);
            _ = await auditWriter
                .RecordPostCommitAsync(
                    AuditEnvelopeFactory.DuplicateMailboxIntakeSuppressed(context, skipTransition.Transition, clock.UtcNow),
                    cancellationToken)
                .ConfigureAwait(false);

            _metrics.RecordDuplicateSuppressed(context.TenantBinding.TenantId);
        }

        RequireCurrentAuthority(context);
        await operationStatusStore.UpdateAsync(context.TenantBinding.TenantId, OperationStatusRecord.OperationIdFor(priorOutcome),
            context.Submission.CorrelationId, existingStatus =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequireCurrentAuthority(context);
            if (existingStatus is not null &&
                (existingStatus.CanonicalRevision is not null || !string.Equals(existingStatus.CommandId, priorOutcome.CommandId, StringComparison.Ordinal)))
            {
                // Replay bookkeeping cannot update a canonical fold or a historical task key now owned by another command.
                return null;
            }

            OperationStatusRecord replayStatus = existingStatus is not null
                ? existingStatus with { LastUpdatedAt = clock.UtcNow < existingStatus.LastUpdatedAt ? existingStatus.LastUpdatedAt : clock.UtcNow }
                : OperationStatusRecord.Accepted(context.TenantBinding.TenantId, priorOutcome, true, clock.UtcNow,
                    idempotencyDecision.Metadata.OperationClass);
            replayStatus = replayStatus with { PriorOutcome = priorOutcome };
            if (string.Equals(idempotencyDecision.Metadata.OperationClass, CoarseIdempotencyOperationClass.MessageIntake.Code, StringComparison.Ordinal))
            {
                replayStatus = replayStatus with
                {
                    OperationClass = CoarseIdempotencyOperationClass.MessageIntake.Code,
                    OriginalOperationId = OperationStatusRecord.OperationIdFor(priorOutcome),
                    DuplicateAttemptCount = replayStatus.DuplicateAttemptCount + 1,
                    DuplicateSafetyNote = "duplicate-provider-message-suppressed",
                    SafeNextActions = existingStatus?.WorkflowStatus is not null ? replayStatus.SafeNextActions
                        : [Hexalith.ChatBot.Contracts.Messages.ChatBotMessageNextActions.None],
                    PartialOutputCodes = [.. (replayStatus.PartialOutputCodes ?? []).Union(["duplicate_suppressed"], StringComparer.Ordinal)],
                };
            }
            return replayStatus;
        }, cancellationToken).ConfigureAwait(false);
        RequireCurrentAuthority(context);
    }

    private void RequireCurrentAuthority(ChatBotGatewayContext context)
    {
        if (context.Actor.Principal is ChatBotAuthorityPrincipal principal && !principal.IsCurrent(clock.UtcNow))
        {
            throw new ChatBotAuthorityLapsedException();
        }
    }

    private async ValueTask QueuePreCommitReplayAsync(
        AuditEnvelope envelope,
        string reasonCode,
        CancellationToken cancellationToken)
    {
        try
        {
            await replayIntentQueue
                .EnqueueAsync(
                    AuditReplayIntent.ForPreCommitReplay(envelope, reasonCode, clock.UtcNow),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Advisory notification cannot replace a safe admission failure.
        }
    }

    private async ValueTask AlertAsync(
        OperatorAlertKind kind,
        AuditEnvelope envelope,
        string reasonCode,
        CancellationToken cancellationToken)
    {
        try
        {
            await operatorAlertSink
                .EmitAsync(
                    new OperatorAlert(
                        kind,
                        reasonCode,
                        envelope.TenantId,
                        envelope.CommandName,
                        envelope.CorrelationId,
                        clock.UtcNow),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Advisory notification cannot replace a safe admission failure.
        }
    }

    private async ValueTask QueueUnresolvedMailboxScopeAsync(
        ChatBotCommandSubmission submission,
        ChatBotAuthenticatedActor actor,
        string reasonCode,
        CancellationToken cancellationToken)
    {
        string commandName = AuditMetadata.SafeCommandName(submission.Request.CommandType);
        const string unresolvedTenant = "unresolved";

        await replayIntentQueue
            .EnqueueAsync(
                new AuditReplayIntent(
                    AuditReplayIntentKind.PreCommitOperationReplay,
                    unresolvedTenant,
                    actor.ActorId,
                    commandName,
                    submission.Request.CommandId,
                    submission.CorrelationId,
                    IdempotencyKey: null,
                    reasonCode,
                    clock.UtcNow),
                cancellationToken)
            .ConfigureAwait(false);

        await operatorAlertSink
            .EmitAsync(
                new OperatorAlert(
                    OperatorAlertKind.TenantScopeUnresolved,
                    reasonCode,
                    unresolvedTenant,
                    commandName,
                    submission.CorrelationId,
                    clock.UtcNow),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask<ChatBotCommandAdmissionDecision> DenyAsync(
        ChatBotCommandSubmission submission,
        string tenantId,
        string actorId,
        string reasonCode,
        CancellationToken cancellationToken)
    {
        try
        {
            await auditWriter
                .RecordAuthorizationFailureAsync(
                    new ChatBotAuthorizationFailureAuditFact(
                        tenantId,
                        actorId,
                        AuditMetadata.SafeCommandName(submission.Request.CommandType),
                        reasonCode,
                        submission.CorrelationId,
                        submission.TaskId,
                        ChatBotSurfaceOrigins.ToWireValue(submission.Origin)),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ChatBotCommandAdmissionDecision.Rejected(ChatBotMessageCodes.DependencyDegraded, submission.CorrelationId, submission.TaskId);
        }

        if (reasonCode != ChatBotRefusalReasonCodes.PolicySnapshotUnavailable)
        {
            authorizationFailureCounter?.Record(tenantId, clock.UtcNow);
        }

        return ChatBotCommandAdmissionDecision.Rejected(reasonCode, submission.CorrelationId, submission.TaskId);
    }

    private static bool IsMailboxIntake(ChatBotCommandSubmission submission)
        => string.Equals(
            submission.Request.CommandType,
            nameof(Contracts.Commands.CaptureMailboxMessageIntake),
            StringComparison.Ordinal);

    private async ValueTask<CoarseIdempotencyDecision> RestoreQueuedOutcomeAsync(
        DaprCoarseIdempotencyStore store,
        ChatBotGatewayContext context,
        string tenantId,
        CoarseIdempotencyDecision pending,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<AuditReplayIntent> intents;
        try
        {
            intents = replayIntentQueue.Snapshot();
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return pending;
        }

        foreach (AuditReplayIntent intent in intents)
        {
            if (intent.Kind != AuditReplayIntentKind.PostCommitAuditReconciliation ||
                intent.AcceptedOutcome is not { } outcome ||
                !string.Equals(intent.TenantId, tenantId, StringComparison.Ordinal) ||
                !string.Equals(intent.CoarseKeyHash, pending.Metadata.CoarseKeyHash, StringComparison.Ordinal) ||
                (pending.Metadata.OperationClass == CoarseIdempotencyOperationClass.CommandExecution.Code &&
                 !string.Equals(outcome.CommandId, context.Submission.Request.CommandId, StringComparison.Ordinal)))
            {
                continue;
            }

            try
            {
                RequireCurrentAuthority(context);
                bool reconciled = await store.ReconcileOutcomeAsync(intent, cancellationToken, pending.Metadata,
                    () => context.Actor.Principal is ChatBotAuthorityPrincipal principal && principal.IsCurrent(clock.UtcNow)).ConfigureAwait(false);
                RequireCurrentAuthority(context);
                if (!reconciled)
                {
                    continue;
                }
                await replayIntentQueue.AcknowledgeAsync(intent, cancellationToken).ConfigureAwait(false);
                RequireCurrentAuthority(context);
                return await idempotencyStore.RecordAdmissionAsync(context, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not ChatBotAuthorityLapsedException)
            {
                // One failed reconciliation cannot hide a later valid intent or replace the safe response.
            }
        }

        return pending;
    }
}
