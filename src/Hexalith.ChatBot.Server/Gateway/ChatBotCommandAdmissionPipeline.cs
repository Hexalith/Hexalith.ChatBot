using System.Text.Json;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Receipts;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Governance.Mailbox;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Contracts.Commands;

using ContractCaptureMailboxMessageIntake = Hexalith.ChatBot.Contracts.Commands.CaptureMailboxMessageIntake;
using WireLifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState;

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
    ChatBotCommandAdmissionCatalog? admissionCatalog = null,
    IChatBotCommittedReceiptReader? committedReceipts = null,
    ChatBotAttemptRecorder? attempts = null,
    PolicyRefusalQualificationObservation? qualificationObservation = null,
    MailboxAuthenticityEvaluator? mailboxAuthenticityEvaluator = null,
    MailboxSourceDataClassContractEvaluator? mailboxDataClassEvaluator = null,
    MailboxIntakeConsentEvaluator? mailboxConsentEvaluator = null,
    MailboxAssociationSourceReader? associationSource = null)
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
        => DenyAsync(context.Submission, context.TenantBinding.TenantId, context.Actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken, context.Actor.RequestContext);

    private readonly IChatBotAdmissionEvidenceValidator _admissionEvidence = admissionEvidence ?? new ChatBotAdmissionEvidenceValidator();
    private readonly ChatBotCommandAdmissionCatalog _admissionCatalog = admissionCatalog ?? new();
    private readonly MailboxAuthenticityEvaluator _mailboxAuthenticityEvaluator = mailboxAuthenticityEvaluator ?? new();
    private readonly MailboxSourceDataClassContractEvaluator _mailboxDataClassEvaluator = mailboxDataClassEvaluator ?? new();
    private readonly MailboxIntakeConsentEvaluator _mailboxConsentEvaluator = mailboxConsentEvaluator ?? new();

    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;
    private static readonly JsonSerializerOptions CommandJson = new(JsonSerializerDefaults.Web);

    /// <summary>Audits a denied SDK transport binding without admitting caller-controlled envelope authority.</summary>
    public ValueTask<ChatBotCommandAdmissionDecision> RejectTransportAsync(CommandEnvelope command, ChatBotRequestContext? context, string reasonCode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ChatBotCommandSubmission metadata = new(context?.Principal ?? new System.Security.Claims.ClaimsPrincipal(),
            new CommandSubmissionRequest { CommandId = AuditMetadata.SafeOptionalToken(command.MessageId) ?? "unavailable", CommandType = AuditMetadata.SafeCommandName(command.CommandType) },
            AuditMetadata.SafeOptionalToken(command.CorrelationId) ?? "unavailable", AuditMetadata.SafeOptionalToken(command.Extensions?.GetValueOrDefault("taskId")), context?.Origin ?? ChatBotSurfaceOrigin.Api);
        return DenyAsync(metadata, context?.TenantId ?? "unavailable", context?.SubjectId ?? "anonymous", reasonCode, cancellationToken, context);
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
            CompleteLowRiskAiAssistance? command = payload.Deserialize<CompleteLowRiskAiAssistance>(CommandJson);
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
            CompleteAiResponseGenerationCancellation? command = payload.Deserialize<CompleteAiResponseGenerationCancellation>(CommandJson);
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

    /// <summary>HTTP admission can return an owner-verified outcome without entering EventStore.</summary>
    public ValueTask<ChatBotCommandAdmissionDecision> AdmitAsync(ChatBotCommandSubmission submission, CancellationToken cancellationToken,
        ICommandDispatcher? dispatcher = null)
        => AdmitAsync(submission, resolveCommittedReceipt: true, cancellationToken, dispatcher);

    /// <summary>SDK admission has no read-only outcome shape and must not consult the canonical receipt source.</summary>
    internal ValueTask<ChatBotCommandAdmissionDecision> AdmitSdkAsync(ChatBotCommandSubmission submission, CancellationToken cancellationToken)
        => AdmitAsync(submission, resolveCommittedReceipt: false, cancellationToken);

    private async ValueTask<ChatBotCommandAdmissionDecision> AdmitAsync(
        ChatBotCommandSubmission submission, bool resolveCommittedReceipt, CancellationToken cancellationToken, ICommandDispatcher? dispatcher = null)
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
                cancellationToken, actor.RequestContext)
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
                ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, cancellationToken, trusted).ConfigureAwait(false);
        }

        // The lifetime ID is metadata about this bound request, not authority to its target.
        ChatBotOperationId? boundOperationId = ChatBotOperationId.TryParse(submission.Request.CommandId, out ChatBotOperationId parsedOperation)
            ? parsedOperation : null;
        ChatBotAuthorityDecision authority = await requestAuthorizer.AuthorizeAsync(trusted, submission.Request.CommandType ?? string.Empty, false, submission.Request.Command, cancellationToken, fallbackAggregateId: submission.Request.CommandId ?? string.Empty).ConfigureAwait(false);
        if (!authority.IsAllowed)
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId, authority.ReasonCode, cancellationToken, trusted, boundOperationId).ConfigureAwait(false);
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
                cancellationToken, trusted, boundOperationId)
                .ConfigureAwait(false);
        }

        if (!commandAllowlist.IsAllowed(submission.Request.CommandType))
        {
            // The shared denial path keeps an audit-store outage typed (dependency degraded) instead of escaping.
            return await DenyAsync(submission, binding.TenantId, actor.ActorId,
                ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, cancellationToken, trusted, boundOperationId).ConfigureAwait(false);
        }

        ChatBotAdmissionProfile? profile = _admissionCatalog.Find(submission.Request.CommandType);
        if (profile is null)
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId,
                ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, cancellationToken, trusted, boundOperationId).ConfigureAwait(false);
        }

        ChatBotGatewayContext context = new(submission, actor, binding, authorizationResult.ServiceClientGrantEvidence, authority.EvidenceReferences);
        context.SelectAdmissionProfile(profile.Value);
        if (TenantPolicyPersistenceGate.Denies(submission.Request.CommandType))
        {
            ChatBotCommandAdmissionDecision denied = await DenyAsync(submission, binding.TenantId, actor.ActorId,
                ChatBotRefusalReasonCodes.PolicySnapshotUnavailable, cancellationToken, trusted, boundOperationId).ConfigureAwait(false);
            // A fallback dependency denial is not the completed HTTP policy-gate refusal.
            if (resolveCommittedReceipt && denied.ReasonCode == ChatBotRefusalReasonCodes.PolicySnapshotUnavailable)
            {
                qualificationObservation?.Observe(submission, binding.TenantId, actor.ActorId);
            }

            return denied;
        }

        Association.AssociationDecisionInput? decision = null;
        if (Association.AssociationDecisionInput.Supports(submission.Request.CommandType))
        {
            try
            {
                decision = Association.AssociationDecisionInput.Parse(submission.Request.CommandType!, submission.Request.Command);
                if (!decision.ValidContract() ||
                    submission.Request.Concurrency is { } guard && (guard.ExpectedRevision != decision.Revision ||
                        guard.DecisionSlotId is not null && guard.DecisionSlotId != decision.Slot))
                {
                    return await RefuseFreshAsync(context, ChatBotMessageCodes.CommandContractInvalid, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
            {
                return await RefuseFreshAsync(context, ChatBotMessageCodes.CommandContractInvalid, cancellationToken).ConfigureAwait(false);
            }
        }

        // A replay compares the original semantic input, not today's revision or fresh policy admission.
        // A6 policy-write denial still applies to every transport, before receipt lookup.
        if (resolveCommittedReceipt)
        {
            ChatBotCommandAdmissionDecision? receipt = await ResolveCommittedReceiptAsync(context, authority.Principal!, decision, cancellationToken).ConfigureAwait(false);
            if (receipt is not null)
            {
                return receipt;
            }
        }

        string? operationFailure = await _admissionEvidence.ValidateOperationAsync(context, cancellationToken).ConfigureAwait(false);
        if (operationFailure is not null)
        {
            // Without a committed receipt reader, an earlier round whose stream already advanced
            // can still replay or conflict via a read-only coarse-admission lookup without reserving.
            if (resolveCommittedReceipt && committedReceipts is null && decision is not null &&
                submission.Request.Concurrency is null &&
                operationFailure == ChatBotMessageCodes.AssociationStaleEvidence &&
                context.AdmissionEvidence is { } staleProof && decision.Revision < staleProof.CurrentRevision)
            {
                if (!authority.Principal!.IsCurrent(clock.UtcNow))
                {
                    return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken, trusted, boundOperationId).ConfigureAwait(false);
                }

                CoarseIdempotencyDecision? existing = await idempotencyStore
                    .TryResolveExistingAsync(context, cancellationToken)
                    .ConfigureAwait(false);
                if (existing is not null)
                {
                    return await ResolveNonProceedDecisionAsync(context, authority.Principal!, decision, existing, readOnly: true, boundOperationId, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            return await RefuseFreshAsync(context, operationFailure, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(submission.Request.CommandType, nameof(Contracts.Commands.ScoreMailboxMessageAssociation), StringComparison.Ordinal) &&
            context.AdmissionEvidence is { CurrentRevision: 1 } initialScoreProof &&
            TryReadInitialScoringTarget(submission.Request.Command, out string? scoreAssociationId, out long scoreExpectedRevision))
        {
            GovernedOperationState? reprocessedState = associationSource is null || string.IsNullOrWhiteSpace(scoreAssociationId)
                ? null
                : await associationSource.ReadDecisionStateAsync(binding.TenantId, scoreAssociationId, initialScoreProof.CurrentRevision, cancellationToken).ConfigureAwait(false);
            if (reprocessedState is not { IsReprocessedReceived: true, AssociationLifecycleState: Contracts.Enums.LifecycleState.Received })
            {
                context.ExpectedAssociationRevision = submission.Request.Concurrency?.ExpectedRevision ?? scoreExpectedRevision;
                return await RefuseFreshAsync(context, ChatBotMessageCodes.AssociationStaleEvidence, cancellationToken).ConfigureAwait(false);
            }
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
                return await RefuseFreshAsync(context, ChatBotMessageCodes.ClassifierIndeterminate, cancellationToken).ConfigureAwait(false);
            }
            if (classification is not null) { context.SetRiskClassification(classification); }
            // A missing or structurally malformed output is checked first: a rejection flag on an output that cannot be
            // trusted must not mask the terminal classifier-indeterminate outcome.
            if (classification?.Record is not { } record || !Enum.IsDefined(record.RiskClass) || record.RiskActionClasses is null ||
                record.InputTuple is null || record.RiskActionClasses.Any(value => !Enum.IsDefined(value)))
            {
                return await RefuseFreshAsync(context, ChatBotMessageCodes.ClassifierIndeterminate, cancellationToken).ConfigureAwait(false);
            }
            // A well-formed unsupported-command rejection keeps the classifier's own precedence over its indeterminate
            // flag (its reason is the unsupported action) and stays the blocked-action refusal.
            if (record.Rejected)
            {
                return await RefuseFreshAsync(context, ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, cancellationToken).ConfigureAwait(false);
            }
            if (classification.RejectionReasonCode == ChatBotMessageCodes.ClassifierIndeterminate || record.IndeterminateReason is not null)
            {
                return await RefuseFreshAsync(context, ChatBotMessageCodes.ClassifierIndeterminate, cancellationToken).ConfigureAwait(false);
            }
            if (classification.Rejected)
            {
                return await RefuseFreshAsync(context, ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, cancellationToken).ConfigureAwait(false);
            }
            string? classificationFailure = await _admissionEvidence.ValidateClassificationAsync(context, cancellationToken).ConfigureAwait(false);
            if (classificationFailure is not null)
            {
                return await RefuseFreshAsync(context, classificationFailure, cancellationToken).ConfigureAwait(false);
            }
        }

        if (profile is ChatBotAdmissionProfile.AiRead or ChatBotAdmissionProfile.AiEffect or ChatBotAdmissionProfile.HumanEffect)
        {
            ChatBotApprovalResult? approval;
            try
            {
                approval = await approvalGate.EvaluateAsync(context, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return await RefuseFreshAsync(context, ChatBotMessageCodes.DependencyDegraded, cancellationToken, approvalRefusal: true).ConfigureAwait(false);
            }
            if (approval is null || !Enum.IsDefined(approval.Kind))
            {
                // An absent or undeclared approval disposition never admits work.
                return await RefuseFreshAsync(context, ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, cancellationToken, approvalRefusal: true).ConfigureAwait(false);
            }
            context.SetApprovalResult(approval);
            if (approval.Kind is ChatBotApprovalResultKind.RoutedToApproval)
            {
                return await RefuseFreshAsync(context, ChatBotMessageCodes.ApprovalRequired, cancellationToken, approval.ReasonCode, approvalRefusal: true).ConfigureAwait(false);
            }
            if (approval.Kind is ChatBotApprovalResultKind.Blocked)
            {
                // Keep the typed terminal outcome of an unreadable, unclassifiable, correction-invalidated,
                // or untrusted-instruction-blocked command; other blocks stay denials.
                string blockedReason = approval.ReasonCode is ChatBotMessageCodes.ClassifierIndeterminate or ChatBotMessageCodes.CommandContractInvalid
                    or ChatBotRefusalReasonCodes.CorrectedContextInvalidated or ChatBotRefusalReasonCodes.UntrustedInstructionDetected
                    ? approval.ReasonCode
                    : ChatBotAuthorizationReasonCodes.CommandNotAllowlisted;
                return await RefuseFreshAsync(context, blockedReason, cancellationToken, approval.ReasonCode, approvalRefusal: true).ConfigureAwait(false);
            }
        }

        string? profileFailure = await _admissionEvidence.ValidateProfileAsync(context, cancellationToken).ConfigureAwait(false);
        if (profileFailure is not null)
        {
            return await RefuseFreshAsync(context, profileFailure, cancellationToken).ConfigureAwait(false);
        }
        if (!authority.Principal!.IsCurrent(clock.UtcNow))
        {
            return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken, trusted, boundOperationId).ConfigureAwait(false);
        }

        LifecycleTransitionValidation lifecycleTransition = lifecycleTransitionGuard.ValidateCommandSubmission(context);
        if (!lifecycleTransition.IsValid)
        {
            return await RefuseFreshAsync(context, LifecycleTransitionReasonCodes.InvalidTransition, cancellationToken).ConfigureAwait(false);
        }

        if (IsMailboxIntake(submission))
        {
            string? mailboxAdmissionFailure = ValidateMailboxIntakeAdmission(context);
            if (mailboxAdmissionFailure is not null)
            {
                AuditEnvelope preCommitEnvelope = AuditEnvelopeFactory.PreCommit(context, lifecycleTransition.Transition, clock.UtcNow);
                AuditWriteResult preCommitAudit;
                try
                {
                    preCommitAudit = await auditWriter.RecordPreCommitAsync(preCommitEnvelope, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ChatBotCommandAdmissionDecision.Rejected(
                        AuditFailureReasonCodes.AuditUnavailable,
                        submission.CorrelationId,
                        submission.TaskId);
                }

                if (!preCommitAudit.Succeeded)
                {
                    await QueuePreCommitReplayAsync(
                        preCommitEnvelope,
                        preCommitAudit.ReasonCode,
                        cancellationToken)
                        .ConfigureAwait(false);
                    await AlertAsync(OperatorAlertKind.AuditUnavailable, preCommitEnvelope, preCommitAudit.ReasonCode, cancellationToken)
                        .ConfigureAwait(false);

                    return ChatBotCommandAdmissionDecision.Rejected(
                        AuditFailureReasonCodes.AuditUnavailable,
                        submission.CorrelationId,
                        submission.TaskId);
                }

                return await RefuseFreshAsync(context, mailboxAdmissionFailure, cancellationToken).ConfigureAwait(false);
            }
        }

        context.SetAdmissionEnvelope(AuditEnvelopeFactory.PreCommit(context, lifecycleTransition.Transition, clock.UtcNow));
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
            return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken, trusted, boundOperationId).ConfigureAwait(false);
        }

        if (decision?.Command is Contracts.Commands.CorrectEmailProjectAssociation)
        {
            // Resolve authorized replays before consulting the mutable capture, workflow or directory.
            var existing = await idempotencyStore.TryResolveExistingAsync(context, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                return await ResolveNonProceedDecisionAsync(context, authority.Principal!, decision, existing, readOnly: true,
                    boundOperationId, cancellationToken).ConfigureAwait(false);
            }

            string? refusal = dispatcher is null ? ChatBotMessageCodes.DependencyDegraded :
                await dispatcher.ValidateFreshCorrectionAsync(context, decision, cancellationToken).ConfigureAwait(false);
            if (refusal is not null)
            {
                return await RefuseFreshAsync(context, refusal, cancellationToken).ConfigureAwait(false);
            }
        }

        CoarseIdempotencyDecision idempotencyDecision = await idempotencyStore
            .RecordAdmissionAsync(context, cancellationToken)
            .ConfigureAwait(false);
        if (idempotencyDecision.Kind != CoarseIdempotencyDecisionKind.Proceed)
        {
            return await ResolveNonProceedDecisionAsync(context, authority.Principal!, decision, idempotencyDecision, readOnly: false, boundOperationId, cancellationToken)
                .ConfigureAwait(false);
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
                return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken, trusted, boundOperationId).ConfigureAwait(false);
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
                return await DenyAsync(submission, binding.TenantId, actor.ActorId, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken, trusted, boundOperationId).ConfigureAwait(false);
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

    private async ValueTask<ChatBotCommandAdmissionDecision> ResolveNonProceedDecisionAsync(
        ChatBotGatewayContext context,
        ChatBotAuthorityPrincipal principal,
        Association.AssociationDecisionInput? decision,
        CoarseIdempotencyDecision idempotencyDecision,
        bool readOnly,
        ChatBotOperationId? boundOperationId,
        CancellationToken cancellationToken)
    {
        ChatBotCommandSubmission submission = context.Submission;
        if (!principal.IsCurrent(clock.UtcNow))
        {
            return await DenyAsync(submission, context.TenantBinding.TenantId, context.Actor.ActorId,
                ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken, context.Actor.RequestContext, boundOperationId)
                .ConfigureAwait(false);
        }

        try
        {
            if (idempotencyDecision.Kind == CoarseIdempotencyDecisionKind.RecoveryPending &&
                idempotencyStore is DaprCoarseIdempotencyStore daprStore)
            {
                idempotencyDecision = await RestoreQueuedOutcomeAsync(
                    daprStore, context, context.TenantBinding.TenantId, idempotencyDecision, readOnly, cancellationToken).ConfigureAwait(false);
            }

            if (decision is not null)
            {
                // A fresh delivery ID is a durable claim. Authorize the stored scope first. If another
                // request wins that identity, check the actual owner's scope before disclosing anything.
                while (idempotencyDecision.Kind is CoarseIdempotencyDecisionKind.ReplayPriorOutcome or CoarseIdempotencyDecisionKind.Conflict)
                {
                    if (!await CanDiscloseDecisionAsync(idempotencyDecision, decision, principal,
                            submission.Request.CommandId, cancellationToken).ConfigureAwait(false))
                    {
                        RequireCurrentAuthority(context);
                        return ChatBotCommandAdmissionDecision.Rejected(ChatBotMessageCodes.CanonicalExecutionUnavailable,
                            submission.CorrelationId, submission.TaskId);
                    }

                    if (idempotencyDecision.ClaimReplayIdentityAsync is not { } claim)
                    {
                        break;
                    }

                    RequireCurrentAuthority(context);
                    if (await claim(() => requestAuthorizer.IsCurrent(principal), cancellationToken).ConfigureAwait(false) is not { } owner)
                    {
                        break;
                    }

                    idempotencyDecision = owner;
                }
            }

            if (idempotencyDecision.Kind == CoarseIdempotencyDecisionKind.ReplayPriorOutcome)
            {
                RequireCurrentAuthority(context);
                await RecordLegacyReplaySideEffectsAsync(context, idempotencyDecision, cancellationToken).ConfigureAwait(false);
                RequireCurrentAuthority(context);
                return ChatBotCommandAdmissionDecision.ReplayPriorOutcome(idempotencyDecision.PriorOutcome!);
            }

            if (idempotencyDecision.Kind == CoarseIdempotencyDecisionKind.Conflict)
            {
                RequireCurrentAuthority(context);
                if (decision is not null)
                {
                    return await DecisionConflictAsync(context, decision, idempotencyDecision.OriginalCommandId!, idempotencyDecision.OriginalDigest!,
                        Association.AssociationRoutingAudit.VerifiedDecisionSlot(context, decision, context.AdmissionEvidence, clock.UtcNow),
                        committed: false, cancellationToken, idempotencyDecision.Pending).ConfigureAwait(false);
                }

                return ChatBotCommandAdmissionDecision.Rejected(
                    CoarseIdempotencyOperationClass.ConflictCodeFor(idempotencyDecision.Metadata.OperationClass),
                    submission.CorrelationId,
                    submission.TaskId);
            }
        }
        catch (ChatBotAuthorityLapsedException)
        {
            return await DenyAsync(submission, context.TenantBinding.TenantId, context.Actor.ActorId,
                ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken, context.Actor.RequestContext, boundOperationId)
                .ConfigureAwait(false);
        }

        return ChatBotCommandAdmissionDecision.Rejected(
            "idempotency_outcome_unavailable",
            submission.CorrelationId,
            submission.TaskId);
    }

    private async ValueTask<bool> CanDiscloseDecisionAsync(CoarseIdempotencyDecision stored,
        Association.AssociationDecisionInput input, ChatBotAuthorityPrincipal principal, string? commandId, CancellationToken token)
    {
        bool sameActor = stored.OriginalRequester == principal.Context.SubjectId;
        bool sameAssociation = stored.OriginalAssociationId is not null
            ? stored.OriginalAssociationId == input.AssociationId
            : stored.SameCoarseKey;
        if (stored.IntakeId != input.IntakeId || !sameAssociation ||
            !ChatBotOperationId.TryParse(stored.OriginalCommandId, out var original) || original.Value != stored.OriginalCommandId ||
            !Association.AssociationDecisionAudit.Digest(stored.OriginalDigest) ||
            !AuditMetadata.IsSafeStableIdentifier(stored.OriginalRequester) ||
            !Association.AssociationDecisionInput.Supports(stored.OriginalCommandType) ||
            !sameActor && (stored.IdentityCollision || !stored.SameCoarseKey || commandId == stored.OriginalCommandId || stored.IsHumanUi != true ||
                principal.Context.ActorClass != "human" || principal.Context.Origin != ChatBotSurfaceOrigin.Ui) ||
            stored.Kind == CoarseIdempotencyDecisionKind.ReplayPriorOutcome &&
                (!sameActor || !stored.SameCoarseKey || stored.OriginalCommandType != input.Command.GetType().Name ||
                 stored.PriorOutcome?.CommandId != original.Value || stored.OriginalDigest != stored.Metadata.CanonicalEquivalenceHash))
        {
            return false;
        }

        if (stored.OriginalCommandType != input.Command.GetType().Name &&
            (!Association.AssociationDecisionInput.Permitted(stored.OriginalCommandType!,
                principal.Context.ActorClass, ChatBotSurfaceOrigins.ToWireValue(principal.Context.Origin)) ||
             !await requestAuthorizer.HasDecisionOperationAuthoritiesAsync(principal,
                [input.AssociationId, input.IntakeId], stored.OriginalCommandType!, token).ConfigureAwait(false)))
        {
            return false;
        }

        // Replays bypass dispatch. The caller's new payload cannot establish the scope of
        // the original review. Only a verified empty set permits a project-free dismissal.
        // For pending same-actor conflicts before dispatch finishes verifying project scope,
        // permit audited pending competition while keeping cross-actor overlap neutral.
        IReadOnlyList<string>? projects = stored.OriginalCommandType switch
        {
            nameof(Contracts.Commands.AssociateEmailToProject) => stored.ResourceProjectId is { } selected ? [selected] : null,
            nameof(Contracts.Commands.CorrectEmailProjectAssociation) => stored.VerifiedDecisionProjects is [var prior, var target] &&
                prior != target && target == stored.ResourceProjectId &&
                Association.Scoring.AssociationScoringInput.IsTenantProject(prior, principal.Context.TenantId!) &&
                Association.Scoring.AssociationScoringInput.IsTenantProject(target, principal.Context.TenantId!)
                ? stored.VerifiedDecisionProjects : null,
            nameof(Contracts.Commands.MarkEmailAssociationNeedsReview) => sameActor ? [] : null,
            nameof(Contracts.Commands.MarkEmailAssociationFailed) => sameActor ? [] : null,
            nameof(Contracts.Commands.SkipEmailAssociation) => [],
            _ => stored.VerifiedDecisionProjects ?? (stored.Pending && sameActor ? [] : null),
        };
        return projects is not null && (projects.Count == 0 ||
            await requestAuthorizer.HasDecisionProjectAuthoritiesAsync(principal, projects,
                stored.OriginalCommandType!, token).ConfigureAwait(false)) &&
            requestAuthorizer.IsCurrent(principal);
    }

    private async ValueTask<ChatBotCommandAdmissionDecision> DecisionConflictAsync(
        ChatBotGatewayContext context, Association.AssociationDecisionInput input, string original, string digest,
        string? authorizedSlot, bool committed, CancellationToken token, bool pending = false)
    {
        var request = context.Submission.Request;
        string reason = CoarseIdempotencyComposer.OperationClassFor(context).ConflictCode;
        if (attempts is null || !await attempts.RecordAsync(ChatBotAttemptKind.InvalidTransition,
            context.Actor.RequestContext, request.CommandType, reason, context.Submission.CorrelationId, token,
            input.AssociationId, null, [
                $"attempt:{Association.AssociationRoutingAudit.Digest((object)input.Command)}",
                $"expected-revision:{input.Revision}", $"original:{original}", $"original-digest:{digest}",
                committed ? "original-digest-kind:receipt-fingerprint" : "original-digest-kind:canonical-equivalence",
            ], ChatBotOperationId.TryParse(request.CommandId, out var operation) ? operation : null,
            authorizedSlot).ConfigureAwait(false))
        {
            reason = AuditFailureReasonCodes.AuditUnavailable;
        }
        else if (pending)
        {
            // The attempt competed with a reservation that can still be released. A fresh
            // authorized read may reopen the round, unlike a conflict with a stored outcome.
            reason = ChatBotMessageCodes.CanonicalExecutionUnavailable;
        }
        return ChatBotCommandAdmissionDecision.Rejected(reason, context.Submission.CorrelationId, context.Submission.TaskId);
    }

    private async ValueTask<ChatBotCommandAdmissionDecision?> ResolveCommittedReceiptAsync(
        ChatBotGatewayContext context, ChatBotAuthorityPrincipal principal, Association.AssociationDecisionInput? decision,
        CancellationToken cancellationToken)
    {
        if (committedReceipts is null)
        {
            // A6/A13: no live owner receipt source. This does not bypass the existing fresh execution refusal.
            return null;
        }

        ChatBotCommandSubmission submission = context.Submission;
        string? operationId = submission.Request.CommandId;
        if (!ChatBotOperationId.TryParse(operationId, out ChatBotOperationId canonicalId) ||
            !string.Equals(canonicalId.Value, operationId, StringComparison.Ordinal) ||
            submission.Request.Concurrency is { ExpectedRevision: < 0 })
        {
            return Refuse(ChatBotMessageCodes.CommandContractInvalid);
        }

        if (!requestAuthorizer.IsCurrent(principal))
        {
            return await DenyAsync(submission, context.TenantBinding.TenantId, context.Actor.ActorId,
                ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken, principal.Context, canonicalId).ConfigureAwait(false);
        }

        string fingerprint;
        try
        {
            fingerprint = ChatBotReceiptFingerprint.Create(context);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return Refuse(ChatBotMessageCodes.CommandContractInvalid);
        }

        try
        {
            ChatBotCommittedReceipt? receipt = await committedReceipts.ReadAsync(principal, decision?.Slot ?? canonicalId.Value, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            // The bound path is read-only while A13 is open. An absent, inaccessible or unavailable receipt
            // gets the same refusal and must not reach a fresh policy check that could reveal the difference.
            if (receipt is null || !requestAuthorizer.IsCurrent(principal))
            {
                return Refuse(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            }

            bool sameActor = receipt.ActorId == principal.Context.SubjectId;
            if (decision is not null && !sameActor && receipt.Outcome?.CommandId == operationId)
            {
                return Refuse(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            }

            bool equivalent = sameActor && receipt.CommandType == submission.Request.CommandType && receipt.Fingerprint == fingerprint;
            IReadOnlyList<ChatBotOwnerAuthorityRequest>? scope = decision is null
                ? sameActor ? receipt.AuthorityScope : null
                : DecisionReceiptScope(receipt, decision, principal, equivalent);
            if (receipt.TenantId != principal.Context.TenantId || scope is null ||
                receipt.CommandType == nameof(Contracts.Commands.ScoreMailboxMessageAssociation) &&
                    !ChatBotRequestAuthorizer.MatchesScoringScope(submission.Request.Command, receipt.AuthorityScope, receipt.ScoringScopeDigest) ||
                !await requestAuthorizer.AuthorizeReceiptScopeAsync(principal, receipt.CommandType, scope, cancellationToken).ConfigureAwait(false))
            {
                // Stored foreign or now-inaccessible data must not distinguish the request from an unverified operation.
                return Refuse(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            }

            if (receipt.Revision <= 0 || receipt.Fingerprint is not { Length: 64 } ||
                !receipt.Fingerprint.All(static character => char.IsAsciiHexDigitLower(character)) ||
                receipt.Outcome is not { } outcome || (decision is null
                    ? outcome.CommandId != operationId || outcome.OperationId != operationId
                    : !ChatBotOperationId.TryParse(outcome.CommandId, out var commandId) || commandId.Value != outcome.CommandId || outcome.OperationId != outcome.CommandId) ||
                !ChatBotCorrelationId.TryParse(outcome.CorrelationId, out _) ||
                outcome.TaskId is not null && !ChatBotTaskId.TryParse(outcome.TaskId, out _) ||
                outcome.AcceptedAt == default || outcome.AcceptedAt.Offset != TimeSpan.Zero || outcome.AcceptedAt > clock.UtcNow ||
                !Enum.IsDefined(outcome.ReasonCode) ||
                !(decision is not null && outcome.LifecycleState is WireLifecycleState.Deferred or WireLifecycleState.NeedsReview
                    or WireLifecycleState.Correcting or WireLifecycleState.CorrectionDelayed) &&
                outcome.LifecycleState is not (WireLifecycleState.Associated or WireLifecycleState.Rejected or WireLifecycleState.Failed or WireLifecycleState.Skipped or WireLifecycleState.Corrected) ||
                outcome.RetryEligible || !requestAuthorizer.IsCurrent(principal))
            {
                return Refuse(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            }

            return equivalent
                ? ChatBotCommandAdmissionDecision.ReplayCommittedOutcome(outcome)
                : decision is not null
                    ? await DecisionConflictAsync(context, decision, outcome.CommandId, receipt.Fingerprint, receipt.DecisionSlotId, committed: true, cancellationToken).ConfigureAwait(false)
                    : Refuse(CoarseIdempotencyComposer.OperationClassFor(context).ConflictCode);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Refuse(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        }

        ChatBotCommandAdmissionDecision Refuse(string reason)
            => ChatBotCommandAdmissionDecision.Rejected(reason, submission.CorrelationId, submission.TaskId);
    }

    private static IReadOnlyList<ChatBotOwnerAuthorityRequest>? DecisionReceiptScope(
        ChatBotCommittedReceipt receipt, Association.AssociationDecisionInput decision, ChatBotAuthorityPrincipal principal, bool equivalent)
    {
        if (receipt.DecisionSlotId != decision.Slot || decision.Revision is not { } revision || revision < 0 ||
            receipt.Revision <= revision || receipt.Outcome is not { } outcome ||
            receipt.ScoringScopeDigest != Association.AssociationRoutingAudit.Digest(receipt.AuthorityScope) ||
            !receipt.AuthorityScope.Any(scope => scope is { Owner: "ChatBot", Authority: "operation" } && scope.ResourceId == decision.AssociationId) ||
            !receipt.AuthorityScope.Any(scope => scope is { Owner: "ChatBot", Authority: "operation" } && scope.ResourceId == decision.IntakeId) ||
            receipt.AuthorityScope.Any(scope => scope.PrincipalId != receipt.ActorId ||
                scope.Owner == "Parties" && scope.ResourceId != receipt.ActorId))
        {
            return null;
        }

        // A separate rationale adds one event to the same commit. A competing request cannot
        // supply the winner's note, so check only the counts possible for its disposition.
        long count = receipt.Revision - revision;
        bool canAnnotate = receipt.CommandType is nameof(Contracts.Commands.AssociateEmailToProject)
            or nameof(Contracts.Commands.RejectEmailProjectAssociation) or nameof(Contracts.Commands.DeferEmailProjectAssociation);
        bool validDisposition = receipt.CommandType switch
        {
            nameof(Contracts.Commands.AssociateEmailToProject) => outcome.LifecycleState == WireLifecycleState.Associated &&
                receipt.AuthorityScope.Any(scope => scope is { Owner: "Projects", Authority: "project" } &&
                    (!equivalent || decision.Command is Contracts.Commands.AssociateEmailToProject confirm && scope.ResourceId == confirm.ProjectId)),
            nameof(Contracts.Commands.RejectEmailProjectAssociation) => outcome.LifecycleState == WireLifecycleState.Rejected,
            nameof(Contracts.Commands.DeferEmailProjectAssociation) => outcome.LifecycleState == WireLifecycleState.Deferred,
            nameof(Contracts.Commands.MarkEmailAssociationNeedsReview) or nameof(Contracts.Commands.ResumeEmailAssociationReview)
                => outcome.LifecycleState == WireLifecycleState.NeedsReview,
            nameof(Contracts.Commands.MarkEmailAssociationFailed) => outcome.LifecycleState == WireLifecycleState.Failed,
            nameof(Contracts.Commands.SkipEmailAssociation) => outcome.LifecycleState == WireLifecycleState.Skipped,
            nameof(Contracts.Commands.CorrectEmailProjectAssociation) => outcome.LifecycleState is WireLifecycleState.Correcting or WireLifecycleState.Corrected &&
                (equivalent
                    ? decision.Command is Contracts.Commands.CorrectEmailProjectAssociation corr &&
                        receipt.AuthorityScope.Any(scope => scope is { Owner: "Projects", Authority: "project" } && scope.ResourceId == corr.PriorProjectId) &&
                        receipt.AuthorityScope.Any(scope => scope is { Owner: "Projects", Authority: "project" } && scope.ResourceId == corr.TargetProjectId)
                    : receipt.AuthorityScope
                        .Where(static scope => scope is { Owner: "Projects", Authority: "project" } && !string.IsNullOrWhiteSpace(scope.ResourceId))
                        .Select(static scope => scope.ResourceId)
                        .Distinct(StringComparer.Ordinal)
                        .Count() >= 2),
            nameof(Contracts.Commands.AddWorkflowResolutionAnnotation) => outcome.LifecycleState is WireLifecycleState.Associated
                or WireLifecycleState.Rejected or WireLifecycleState.Deferred or WireLifecycleState.NeedsReview or WireLifecycleState.Skipped
                or WireLifecycleState.Failed or WireLifecycleState.Corrected or WireLifecycleState.Correcting or WireLifecycleState.CorrectionDelayed,
            _ => false,
        };
        if (!validDisposition || count > (canAnnotate ? 2 : 1) ||
            equivalent && count != (canAnnotate && !string.IsNullOrWhiteSpace(decision.Note) ? 2 : 1))
        {
            return null;
        }

        if (receipt.ActorId == principal.Context.SubjectId) { return receipt.AuthorityScope; }

        // The shared review slot allows a conflict only. Reauthorize the winning resources
        // under the current reviewer's own identity before disclosing that the slot is occupied.
        if (principal.Context.ActorClass != "human" || principal.Context.Origin != ChatBotSurfaceOrigin.Ui ||
            !AuditMetadata.IsSafeStableIdentifier(receipt.ActorId) ||
            receipt.AuthorityScope.Any(scope => scope.ActorClass != "human" || scope.Origin != ChatBotSurfaceOrigin.Ui))
        {
            return null;
        }

        return [.. receipt.AuthorityScope.Select(scope => scope with
        {
            PrincipalId = principal.Context.SubjectId,
            ResourceId = scope.Owner == "Parties" ? principal.Context.SubjectId : scope.ResourceId,
        })];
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

    // Only the explicitly separate legacy compatibility path can maintain its historical mailbox and status bookkeeping.
    private async ValueTask RecordLegacyReplaySideEffectsAsync(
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

    private async ValueTask<ChatBotCommandAdmissionDecision> RefuseFreshAsync(
        ChatBotGatewayContext context, string code, CancellationToken cancellationToken,
        string? storedReason = null, bool approvalRefusal = false)
    {
        bool staleAssociation = code == ChatBotMessageCodes.AssociationStaleEvidence;
        bool transition = staleAssociation || code is LifecycleTransitionReasonCodes.InvalidTransition or ChatBotRefusalReasonCodes.ApprovalStateInvalid;
        bool associationDecision = Association.AssociationDecisionInput.Supports(context.Submission.Request.CommandType);
        if ((staleAssociation || associationDecision) && attempts is null)
        {
            return ChatBotCommandAdmissionDecision.Rejected(AuditFailureReasonCodes.AuditUnavailable, context.Submission.CorrelationId, context.Submission.TaskId);
        }
        bool ai = context.AdmissionProfile is ChatBotAdmissionProfile.AiRead or ChatBotAdmissionProfile.AiEffect;
        bool mailboxIntake = context.AdmissionProfile == ChatBotAdmissionProfile.MailboxIntake;
        if (attempts is not null && (transition || ai || approvalRefusal || mailboxIntake || associationDecision))
        {
            ChatBotAuthorityPrincipal? principal = context.Actor.Principal as ChatBotAuthorityPrincipal;
            bool current = principal is not null && requestAuthorizer.IsCurrent(principal);
            string? scope = current ? principal!.ReceiptScope
                .FirstOrDefault(static scope => scope is { Owner: "ChatBot" } && scope.Authority != "service-grant")?.ResourceId : null;
            var proof = context.AdmissionEvidence;
            var request = context.Submission.Request;
            ChatBotOperationId? operationId = current && ChatBotOperationId.TryParse(request.CommandId, out ChatBotOperationId parsed)
                ? parsed : null;
            DateTimeOffset now = clock.UtcNow;
            // HTTP concurrency metadata is only a claim. Record a slot only when the current decision owner's
            // proof binds this exact human, tenant, command, operation and submitted slot.
            string? decisionSlot = operationId is not null &&
                principal!.Context.ActorClass == "human" &&
                request.CommandType is nameof(Contracts.Commands.DecideAiActionApproval) or nameof(Contracts.Commands.DecideOutboundApproval) &&
                proof is { AuthorizedDecisionSlotId: not null } &&
                proof.Profile == context.AdmissionProfile && proof.TenantId == context.TenantBinding.TenantId &&
                proof.ActorId == context.Actor.ActorId && proof.CommandType == request.CommandType && proof.OperationId == request.CommandId &&
                proof.ObservedAt <= now && now < proof.ExpiresAt &&
                string.Equals(proof.AuthorizedDecisionSlotId, request.Concurrency?.DecisionSlotId, StringComparison.Ordinal)
                ? proof.AuthorizedDecisionSlotId : null;
            if (operationId is not null && associationDecision && code != ChatBotMessageCodes.CommandContractInvalid)
            {
                var decision = Association.AssociationDecisionInput.Parse(request.CommandType, request.Command);
                decisionSlot = Association.AssociationRoutingAudit.VerifiedDecisionSlot(context, decision, proof, now);
            }
            string? policyRef = current ? AttemptPolicyReference(context, now, approvalRefusal) : null;
            ChatBotAttemptKind kind = transition ? ChatBotAttemptKind.InvalidTransition :
                ai ? ChatBotAttemptKind.BlockedAi :
                mailboxIntake && context.Actor.RequestContext?.IsMachine == true ? ChatBotAttemptKind.ServiceClientFailure :
                ChatBotAttemptKind.AuthorizationDenial;
            IReadOnlyList<string>? evidence = staleAssociation
                ? Association.AssociationRoutingAudit.AttemptEvidence(context, context.ExpectedAssociationRevision ?? 0, current ? proof : null, now)
                : context.AuthorityEvidenceReferences;
            bool recorded = await attempts.RecordAsync(kind, context.Actor.RequestContext, request.CommandType, storedReason ?? code,
                context.Submission.CorrelationId, cancellationToken, scope, policyRef, evidence,
                operationId, decisionSlot).ConfigureAwait(false);
            if ((staleAssociation || associationDecision) && !recorded)
            {
                code = AuditFailureReasonCodes.AuditUnavailable;
            }
        }

        return ChatBotCommandAdmissionDecision.Rejected(code, context.Submission.CorrelationId, context.Submission.TaskId);
    }

    private static string? AttemptPolicyReference(ChatBotGatewayContext context, DateTimeOffset now, bool approvalRefusal)
    {
        if (approvalRefusal)
        {
            // Profile evidence must not stand in for the snapshot actually evaluated by a refusing gate.
            return context.ApprovalResult is { ResolvedPolicyVersion: > 0 } decision &&
                decision.ResolvedPolicyTenantId == context.TenantBinding.TenantId && SafeSnapshotId(decision.PolicySnapshotId)
                ? $"{decision.PolicySnapshotId}:{decision.ResolvedPolicyVersion}" : null;
        }

        var request = context.Submission.Request;
        if (context.AdmissionEvidence is not { Policy: { IsValid: true, IsFresh: true, PolicyVersion: > 0 } policy } proof ||
            proof.ObservedAt > now || proof.ExpiresAt <= now || proof.ObservedAt >= proof.ExpiresAt ||
            proof.Profile != context.AdmissionProfile || proof.ActorId != context.Actor.ActorId ||
            proof.OperationId != request.CommandId || proof.CommandType != request.CommandType ||
            proof.TenantId != context.TenantBinding.TenantId || policy.TenantId != proof.TenantId ||
            !SafeSnapshotId(policy.PolicySnapshotId))
        {
            return null;
        }

        // A malformed claimed snapshot cannot turn a safe refusal into an unhandled decoding failure.
        try
        {
            JsonElement command = request.Command is JsonElement element
                ? element : JsonSerializer.SerializeToElement(request.Command, CommandJson);
            return command.ValueKind == JsonValueKind.Object &&
                command.EnumerateObject().Any(property => property.Name.Equals("policySnapshotId", StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() == policy.PolicySnapshotId)
                ? $"{policy.PolicySnapshotId}:{policy.PolicyVersion}" : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return null;
        }

        static bool SafeSnapshotId(string? snapshot) => snapshot != ChatBotAttemptRecorder.Unavailable &&
            Contracts.Commands.TenantPolicySchema.IsSafePolicyToken(snapshot) && AuditMetadata.IsSafeStableIdentifier(snapshot);
    }

    private async ValueTask<ChatBotCommandAdmissionDecision> DenyAsync(
        ChatBotCommandSubmission submission,
        string tenantId,
        string actorId,
        string reasonCode,
        CancellationToken cancellationToken,
        ChatBotRequestContext? trustedActor = null,
        ChatBotOperationId? boundOperationId = null)
    {
        if (attempts is not null)
        {
            string rawOperation = submission.Request.CommandType ?? string.Empty;
            string operation = requestAuthorizer.IsKnownOperation(rawOperation, false)
                ? rawOperation : ChatBotAttemptRecorder.Unavailable;
            _ = await attempts.RecordAsync(trustedActor?.IsMachine == true ? ChatBotAttemptKind.ServiceClientFailure :
                ChatBotAttemptKind.AuthorizationDenial, trustedActor, operation, reasonCode, submission.CorrelationId,
                cancellationToken, boundOperationId: boundOperationId).ConfigureAwait(false);
        }

        // Compatibility telemetry only. The in-memory authorization signal is not a durable attempt or mutation receipt.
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

    private string? ValidateMailboxIntakeAdmission(ChatBotGatewayContext context)
    {
        ContractCaptureMailboxMessageIntake? command;
        try
        {
            command = context.Submission.Request.Command switch
            {
                ContractCaptureMailboxMessageIntake typed => typed,
                JsonElement element when element.ValueKind == JsonValueKind.Object => element.Deserialize<ContractCaptureMailboxMessageIntake>(CommandJson),
                null => null,
                object other => JsonSerializer.SerializeToElement(other, CommandJson).Deserialize<ContractCaptureMailboxMessageIntake>(CommandJson),
            };
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return ChatBotMessageCodes.CommandContractInvalid;
        }

        if (!MailboxIntakeStructuralValidator.IsStructurallyValid(command))
        {
            return ChatBotMessageCodes.CommandContractInvalid;
        }

        MailboxAuthenticityDecision authenticity = _mailboxAuthenticityEvaluator.Evaluate(command!);
        if (authenticity.IsInvalidPolicy)
        {
            return authenticity.ReasonCode;
        }

        MailboxSourceDataClassContractDecision dataClass = _mailboxDataClassEvaluator.Evaluate(command!);
        if (!dataClass.IsApproved)
        {
            return dataClass.ReasonCode;
        }

        MailboxIntakeConsentDecision consent = _mailboxConsentEvaluator.Evaluate(command!);
        if (!consent.IsSatisfied)
        {
            return consent.ReasonCode;
        }

        return null;
    }

    private async ValueTask<CoarseIdempotencyDecision> RestoreQueuedOutcomeAsync(
        DaprCoarseIdempotencyStore store,
        ChatBotGatewayContext context,
        string tenantId,
        CoarseIdempotencyDecision pending,
        bool readOnly,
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
                return readOnly
                    ? await idempotencyStore.TryResolveExistingAsync(context, cancellationToken).ConfigureAwait(false) ?? pending
                    : await idempotencyStore.RecordAdmissionAsync(context, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not ChatBotAuthorityLapsedException)
            {
                // One failed reconciliation cannot hide a later valid intent or replace the safe response.
            }
        }

        return pending;
    }

    private static bool TryReadInitialScoringTarget(object? command, out string? associationId, out long expectedRevision)
    {
        associationId = null;
        expectedRevision = 0;
        if (command is null)
        {
            return false;
        }

        if (command is Contracts.Commands.ScoreMailboxMessageAssociation typed)
        {
            if (typed.PendingOperationId is not null)
            {
                return false;
            }

            associationId = typed.AssociationId;
            expectedRevision = typed.ExpectedRevision ?? 0;
            return true;
        }

        JsonElement payload = command is JsonElement element
            ? element
            : JsonSerializer.SerializeToElement(command, CommandJson);
        if (payload.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (payload.TryGetProperty("pendingOperationId", out JsonElement pending) &&
            pending.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(pending.GetString()))
        {
            return false;
        }

        if (payload.TryGetProperty("associationId", out JsonElement assoc) && assoc.ValueKind == JsonValueKind.String)
        {
            associationId = assoc.GetString();
        }

        if (payload.TryGetProperty("expectedRevision", out JsonElement rev) && rev.TryGetInt64(out long parsedRev))
        {
            expectedRevision = parsedRev;
        }

        return true;
    }
}
