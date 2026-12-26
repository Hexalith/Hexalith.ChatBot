using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Observability;

namespace Hexalith.ChatBot.Server.Gateway;

internal sealed class CommandGateway(
    ChatBotCommandAdmissionPipeline admission,
    IIdempotencyStore idempotencyStore,
    IAuditWriter auditWriter,
    IAuditReplayIntentQueue replayIntentQueue,
    IOperatorAlertSink operatorAlertSink,
    IOperationStatusStore operationStatusStore,
    ISystemClock clock,
    ICommandDispatcher dispatcher,
    IChatBotProblemDetailsFactory problemDetailsFactory)
{
    public CommandGateway(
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
        ICommandDispatcher dispatcher,
        IChatBotProblemDetailsFactory problemDetailsFactory,
        ISpineCommandAllowlist commandAllowlist,
        IChatBotMetrics? metrics = null,
        IAuthorizationFailureCounter? authorizationFailureCounter = null,
        ChatBotRequestAuthorizer? requestAuthorizer = null,
        IChatBotAdmissionEvidenceValidator? admissionEvidence = null,
        ChatBotAttemptRecorder? attempts = null)
        : this(
            new ChatBotCommandAdmissionPipeline(
                authentication,
                tenantBinding,
                authorization,
                riskClassifier,
                approvalGate,
                idempotencyStore,
                auditWriter,
                replayIntentQueue,
                operatorAlertSink,
                operationStatusStore,
                clock,
                lifecycleTransitionGuard,
                commandAllowlist,
                requestAuthorizer ?? new ChatBotRequestAuthorizer(new ChatBotAuthorityCatalog(), new UnavailableChatBotOwnerAuthorityProvider(), clock, new ServiceClientGrantProjectionCache(clock)),
                metrics,
                authorizationFailureCounter,
                admissionEvidence,
                attempts: attempts),
            idempotencyStore,
            auditWriter,
            replayIntentQueue,
            operatorAlertSink,
            operationStatusStore,
            clock,
            dispatcher,
            problemDetailsFactory)
    {
    }

    public async ValueTask<ChatBotGatewayResult> SubmitAsync(ChatBotCommandSubmission submission, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(submission);

        ChatBotCommandAdmissionDecision admissionDecision;
        try
        {
            admissionDecision = await admission.AdmitAsync(submission, cancellationToken, dispatcher).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateDependencyUnavailable(submission.CorrelationId, submission.TaskId));
        }

        if (admissionDecision.Kind is ChatBotCommandAdmissionDecisionKind.ReplayCommittedOutcome or ChatBotCommandAdmissionDecisionKind.ReplayPriorOutcome)
        {
            CommandSubmissionResponse stored = admissionDecision.PriorOutcome!;
            // Normalize only the wire view. Replaying a historical receipt does not rewrite it or dispatch.
            CommandSubmissionResponse replay = new()
            {
                CommandId = stored.CommandId,
                CorrelationId = stored.CorrelationId,
                OperationId = OperationStatusRecord.OperationIdFor(stored),
                TaskId = string.IsNullOrWhiteSpace(stored.TaskId) ? null : stored.TaskId,
                LifecycleState = stored.LifecycleState,
                AcceptedAt = stored.AcceptedAt.ToUniversalTime(),
                ReasonCode = stored.ReasonCode,
                RetryEligible = stored.RetryEligible,
            };
            replay.PriorOutcome = new PriorCommandOutcome
            {
                CommandId = replay.CommandId,
                CorrelationId = replay.CorrelationId,
                OperationId = replay.OperationId,
                TaskId = replay.TaskId,
                LifecycleState = replay.LifecycleState,
                AcceptedAt = replay.AcceptedAt,
                ReasonCode = replay.ReasonCode,
                RetryEligible = replay.RetryEligible,
            };
            return ChatBotGatewayResult.AcceptedResult(replay);
        }

        if (!admissionDecision.IsAccepted)
        {
            return Denied(admissionDecision);
        }

        // The shipped admission validators refuse before this legacy flow while the owner transaction is unavailable.
        // A legacy dispatch receipt, reserved identity, or audit write is not a canonical commit.
        ChatBotGatewayContext context = admissionDecision.Context!;
        CoarseIdempotencyMetadata idempotency = admissionDecision.Idempotency!;
        LifecycleTransitionDefinition transition = admissionDecision.LifecycleTransition!;
        CommandSubmissionResponse response = new()
        {
            CommandId = submission.Request.CommandId,
            CorrelationId = submission.CorrelationId,
            TaskId = submission.TaskId,
            OperationId = submission.Request.CommandId,
            LifecycleState = LifecycleState.Proposed,
            AcceptedAt = clock.UtcNow.ToUniversalTime(),
            ReasonCode = ChatBotMessageCode.Command_accepted,
            RetryEligible = false,
        };

        if (context.Actor.Principal is Hexalith.ChatBot.Server.Authorization.ChatBotAuthorityPrincipal authority && !authority.IsCurrent(clock.UtcNow))
        {
            await AbortSafelyAsync(idempotency, cancellationToken).ConfigureAwait(false);
            return Denied(await admission.RejectAuthorityLapseAsync(context, cancellationToken).ConfigureAwait(false));
        }

        context.SetPreparedAcceptedAt(response.AcceptedAt);
        context.SetDispatchTargetBinding((aggregateId, token) =>
            idempotencyStore.BindDispatchTargetAsync(idempotency, response, aggregateId, token));
        try
        {
            if (!await idempotencyStore.PrepareDispatchAsync(idempotency, response, cancellationToken).ConfigureAwait(false))
            {
                await AbortSafelyAsync(idempotency, cancellationToken).ConfigureAwait(false);
                return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateDependencyUnavailable(submission.CorrelationId, submission.TaskId));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Preparation has not returned to dispatch. Even an acknowledgement lost to
            // cancellation can be released using its exact prepared response and owner.
            await AbortUndispatchedIndependentlyAsync(idempotency, response).ConfigureAwait(false);
            throw;
        }
        catch (Exception)
        {
            // Preparation never returned to dispatch, so even a committed-then-lost preparation write is proven
            // undispatched: retry the exact-prepared release when the store's own fence could not be persisted.
            // A dependency-owned cancellation while the caller is live is the same store outage.
            await AbortUndispatchedIndependentlyAsync(idempotency, response).ConfigureAwait(false);
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateDependencyUnavailable(submission.CorrelationId, submission.TaskId));
        }

        if (context.Actor.Principal is Hexalith.ChatBot.Server.Authorization.ChatBotAuthorityPrincipal preparedAuthority && !preparedAuthority.IsCurrent(clock.UtcNow))
        {
            await AbortUndispatchedIndependentlyAsync(idempotency, response).ConfigureAwait(false);
            return Denied(await admission.RejectAuthorityLapseAsync(context, cancellationToken).ConfigureAwait(false));
        }

        ChatBotDispatchResult dispatchResult;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            dispatchResult = await dispatcher.DispatchAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (AssociationCommitRefusedException refusal) when (!context.ExternalEffectAttempted)
        {
            await AbortUndispatchedIndependentlyAsync(idempotency, response).ConfigureAwait(false);
            return ChatBotGatewayResult.Denied(refusal.Reason switch
            {
                Contracts.Messages.ChatBotMessageCodes.AssociationStaleEvidence when Association.AssociationDecisionInput.Supports(submission.Request.CommandType) ||
                    string.Equals(submission.Request.CommandType, nameof(Contracts.Commands.ReprocessEmailAssociation), StringComparison.Ordinal) =>
                    problemDetailsFactory.CreateIdempotencyConflict(submission.CorrelationId, submission.TaskId, refusal.Reason),
                ChatBotAuthorizationReasonCodes.AuthorizationDenied or Contracts.Messages.ChatBotRefusalReasonCodes.CorrectedContextInvalidated
                    or Governance.AiMediation.TaskIntentReasonCodes.StaleCorrectedContext =>
                    problemDetailsFactory.CreateAuthorizationProblem(refusal.Reason, submission.CorrelationId, submission.TaskId),
                Contracts.Messages.ChatBotMessageCodes.AuditUnavailable =>
                    problemDetailsFactory.CreateAuditUnavailable(submission.CorrelationId, submission.TaskId),
                _ => problemDetailsFactory.CreateDependencyUnavailable(submission.CorrelationId, submission.TaskId),
            });
        }
        catch (ChatBotAuthorityLapsedException) when (!context.ExternalEffectAttempted)
        {
            await AbortUndispatchedIndependentlyAsync(idempotency, response).ConfigureAwait(false);
            return Denied(await admission.RejectAuthorityLapseAsync(context, cancellationToken).ConfigureAwait(false));
        }
        catch (MailboxAssociationContextUnavailableException blocked) when (!context.ExternalEffectAttempted)
        {
            await AbortUndispatchedIndependentlyAsync(idempotency, response).ConfigureAwait(false);
            // Release can await a store. Revalidate both owner windows at the final disclosure boundary.
            Contracts.Queries.MailboxAssociationContextStatus? status = context.Actor.Principal is ChatBotAuthorityPrincipal
                { Context.ActorClass: "human" } principal && principal.IsCurrent(clock.UtcNow) ? blocked.AuthorizedStatus : null;
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateMailboxAssociationContextUnavailable(
                submission.CorrelationId, submission.TaskId, status));
        }
        catch (CommandDispatchValidationException) when (!context.ExternalEffectAttempted)
        {
            await AbortUndispatchedIndependentlyAsync(idempotency, response).ConfigureAwait(false);
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateValidationProblem(submission.CorrelationId, submission.TaskId));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (!context.ExternalEffectAttempted)
            {
                await AbortUndispatchedIndependentlyAsync(idempotency, response).ConfigureAwait(false);
            }
            throw;
        }
        catch (Exception ex)
        {
            // A dependency-owned cancellation while the caller is live is a dispatch outage, classified below by
            // whether an external write was attempted.
            if (ex is CommandNotSubmittedException or CommandDefinitivelyRefusedException ||
                (ex is OperationCanceledException && !context.ExternalEffectAttempted))
            {
                // Either no external write was attempted, or EventStore definitively refused the only one: release
                // the exact prepared ownership so a retry can dispatch again under EventStore message-ID dedupe. The
                // release uses a bounded independent token so caller cancellation cannot strand proven-undispatched
                // ownership in Dispatching.
                await AbortUndispatchedIndependentlyAsync(idempotency, response).ConfigureAwait(false);
            }
            else
            {
                // A possibly committed external write keeps its fenced ownership until authoritative recovery.
                await AbortSafelyAsync(idempotency, cancellationToken).ConfigureAwait(false);
            }
            AuditEnvelope preCommitEnvelope = AuditEnvelopeFactory.PreCommit(context, transition, clock.UtcNow);
            await QueueReplayIntentAsync(
                AuditReplayIntentKind.PreCommitOperationReplay,
                preCommitEnvelope,
                "dispatch_unavailable",
                cancellationToken)
                .ConfigureAwait(false);
            await AlertAsync(OperatorAlertKind.AuditUnavailable, preCommitEnvelope, "dispatch_unavailable", cancellationToken)
                .ConfigureAwait(false);

            return ChatBotGatewayResult.Denied(
                problemDetailsFactory.CreateDispatchUnavailable(submission.CorrelationId, submission.TaskId));
        }

        try
        {
            // These payloads omit the Project scope. Persist only the grants refreshed by
            // the dispatcher. A missing scope is distinct from a verified empty set.
            if (submission.Request.CommandType is nameof(Contracts.Commands.RejectEmailProjectAssociation)
                or nameof(Contracts.Commands.DeferEmailProjectAssociation) or nameof(Contracts.Commands.ResumeEmailAssociationReview)
                or nameof(Contracts.Commands.AddWorkflowResolutionAnnotation) &&
                context.Actor.Principal is ChatBotAuthorityPrincipal { ScoringReceiptScope: { } scope })
            {
                idempotency = idempotency with
                {
                    VerifiedDecisionProjects = [.. scope.Where(item => item is { Owner: "Projects", Authority: "project" })
                        .Select(item => item.ResourceId).Distinct(StringComparer.Ordinal)],
                };
                context.SetIdempotency(idempotency);
            }

            // Observe SDK success in the dispatcher, but persist it only at the existing post-dispatch receipt
            // boundary, after workflow startup. Failure here must not create an earlier scheduling-loss boundary.
            if (context.SdkSubmissionAccepted &&
                !await idempotencyStore.ConfirmSdkSubmissionAcceptedAsync(idempotency, response,
                    context.PreparedAggregateId!, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("SDK submission acceptance could not be durably confirmed.");
            }

            await idempotencyStore
                .RecordOutcomeAsync(idempotency, response, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A dependency-owned cancellation of the receipt write is a receipt outage while the caller is live, so it
            // takes the same reconciliation path instead of skipping it.
            AuditEnvelope failedReceiptEnvelope = AuditEnvelopeFactory.PostCommit(context, dispatchResult with { AcceptedAt = response.AcceptedAt }, transition, clock.UtcNow);
            bool auditEvidenceRetained = false;
            try
            {
                // SDK submission is accepted; owner commit is not established. Persist the metadata-only outcome
                // evidence in the independent audit seam before returning a retryable error.
                AuditWriteResult fallbackAudit = await auditWriter.RecordPostCommitAsync(failedReceiptEnvelope, cancellationToken).ConfigureAwait(false);
                auditEvidenceRetained = fallbackAudit.Succeeded;
            }
            catch (Exception auditException) when (auditException is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // The process-local replay intent and alert still carry the exact safe outcome.
            }

            string recoveryReason = auditEvidenceRetained
                ? "idempotency_outcome_unavailable"
                : "post_commit_evidence_unavailable";
            await QueueReplayIntentAsync(
                AuditReplayIntentKind.PostCommitAuditReconciliation,
                failedReceiptEnvelope,
                recoveryReason,
                cancellationToken,
                response,
                idempotency).ConfigureAwait(false);
            await AlertAsync(
                OperatorAlertKind.PostCommitAuditReconciliationRequired,
                failedReceiptEnvelope,
                recoveryReason,
                cancellationToken).ConfigureAwait(false);
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateDependencyUnavailable(submission.CorrelationId, submission.TaskId));
        }

        AuditEnvelope postCommitEnvelope = AuditEnvelopeFactory.PostCommit(context, dispatchResult with { AcceptedAt = response.AcceptedAt }, transition, clock.UtcNow);
        AuditWriteResult postCommitAudit;
        try
        {
            postCommitAudit = await auditWriter.RecordPostCommitAsync(postCommitEnvelope, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            postCommitAudit = AuditWriteResult.Unavailable(AuditFailureReasonCodes.PostCommitAuditFailed);
        }

        if (!postCommitAudit.Succeeded)
        {
            await QueueReplayIntentAsync(
                AuditReplayIntentKind.PostCommitAuditReconciliation,
                postCommitEnvelope,
                postCommitAudit.ReasonCode,
                cancellationToken)
                .ConfigureAwait(false);
            await AlertAsync(
                OperatorAlertKind.PostCommitAuditReconciliationRequired,
                postCommitEnvelope,
                postCommitAudit.ReasonCode,
                cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            OperationStatusRecord receiptStatus = OperationStatusRecord.Accepted(
                context.TenantBinding.TenantId, response, !postCommitAudit.Succeeded, clock.UtcNow, idempotency.OperationClass);
            await operationStatusStore
                .UpdateAsync(receiptStatus.TenantId, receiptStatus.OperationId, receiptStatus.CorrelationId,
                    current => OperationStatusUpdatePolicy.MergeAcceptance(current, receiptStatus), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The receipt is already durable. A same-ID replay can initialize the missing read model.
            await AlertAsync(OperatorAlertKind.DependencyDegraded, postCommitEnvelope, "operation_status_unavailable", cancellationToken)
                .ConfigureAwait(false);
        }

        return ChatBotGatewayResult.AcceptedResult(response, !postCommitAudit.Succeeded);
    }

    /// <summary>
    /// Releases exact prepared ownership proven not to have committed, using a bounded token independent of the caller.
    /// </summary>
    private async ValueTask AbortUndispatchedIndependentlyAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse prepared)
    {
        using CancellationTokenSource cleanup = new(TimeSpan.FromSeconds(5));
        try
        {
            await idempotencyStore.AbortUndispatchedAsync(metadata, prepared, cleanup.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Cleanup cannot replace the caller's outcome. A persisted abort fence
            // is recoverable; an unavailable fence conservatively retains ownership.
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
            // Durable abort/lease fencing permits later cleanup without changing this safe failure response, including
            // after a store-owned cancellation while the caller is still live.
        }
    }

    private ChatBotGatewayResult Denied(ChatBotCommandAdmissionDecision decision)
    {
        string reasonCode = decision.ReasonCode ?? ChatBotAuthorizationReasonCodes.AuthorizationDenied;
        if (string.Equals(reasonCode, AuditFailureReasonCodes.AuditUnavailable, StringComparison.Ordinal))
        {
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateAuditUnavailable(decision.CorrelationId, decision.TaskId));
        }

        if (reasonCode == Contracts.Messages.ChatBotMessageCodes.ApprovalRequired)
        {
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateApprovalRequired(decision.CorrelationId, decision.TaskId));
        }
        if (reasonCode == Contracts.Messages.ChatBotMessageCodes.ClassifierIndeterminate)
        {
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateClassifierIndeterminate(decision.CorrelationId, decision.TaskId));
        }
        if (reasonCode is Contracts.Messages.ChatBotMessageCodes.CommandContractInvalid
            or Contracts.Messages.ChatBotMessageCodes.AuthenticityStrictnessInvalid
            or Contracts.Messages.ChatBotMessageCodes.ConsentBasisMissing
            or Contracts.Messages.ChatBotMessageCodes.A6ContractUnapproved)
        {
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateValidationProblem(decision.CorrelationId, decision.TaskId, reasonCode));
        }

        if (reasonCode == Contracts.Messages.ChatBotMessageCodes.CanonicalExecutionUnavailable)
        {
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateCanonicalExecutionUnavailable(decision.CorrelationId, decision.TaskId));
        }

        if (reasonCode is "idempotency_outcome_unavailable" or Contracts.Messages.ChatBotRefusalReasonCodes.PolicySnapshotUnavailable
            or Contracts.Messages.ChatBotMessageCodes.DependencyDegraded)
        {
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateDependencyUnavailable(decision.CorrelationId, decision.TaskId));
        }

        if (string.Equals(reasonCode, LifecycleTransitionReasonCodes.InvalidTransition, StringComparison.Ordinal) ||
            reasonCode == Contracts.Messages.ChatBotRefusalReasonCodes.ApprovalStateInvalid)
        {
            // An approval in the wrong state is a lifecycle conflict on an existing decision, not an authorization denial.
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateInvalidLifecycleTransition(decision.CorrelationId, decision.TaskId));
        }

        if (reasonCode == Contracts.Messages.ChatBotMessageCodes.ProjectAiContextPackageUnavailable)
        {
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateProjectAiContextPackageUnavailable(decision.CorrelationId, decision.TaskId));
        }

        if (reasonCode == Contracts.Messages.ChatBotMessageCodes.AssociationStaleEvidence ||
            reasonCode.StartsWith("idempotency_conflict_", StringComparison.Ordinal))
        {
            return ChatBotGatewayResult.Denied(problemDetailsFactory.CreateIdempotencyConflict(decision.CorrelationId, decision.TaskId, reasonCode));
        }

        return ChatBotGatewayResult.Denied(string.Equals(reasonCode, ChatBotAuthorizationReasonCodes.CommandNotAllowlisted, StringComparison.Ordinal)
            ? problemDetailsFactory.CreateCommandNotAllowlisted(decision.CorrelationId, decision.TaskId)
            : problemDetailsFactory.CreateAuthorizationProblem(reasonCode, decision.CorrelationId, decision.TaskId));
    }

    private async ValueTask QueueReplayIntentAsync(
        AuditReplayIntentKind kind,
        AuditEnvelope envelope,
        string reasonCode,
        CancellationToken cancellationToken,
        CommandSubmissionResponse? acceptedOutcome = null,
        CoarseIdempotencyMetadata? idempotency = null)
    {
        try
        {
            await replayIntentQueue
                .EnqueueAsync(
                    new AuditReplayIntent(
                        kind,
                        envelope.TenantId,
                        envelope.ActorId,
                        envelope.CommandName,
                        envelope.ResourceId,
                        envelope.CorrelationId,
                        envelope.IdempotencyKey,
                        reasonCode,
                        clock.UtcNow,
                        acceptedOutcome,
                        idempotency?.CoarseKeyHash,
                        idempotency?.IdentityKeyHash,
                        idempotency?.VerifiedDecisionProjects),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Operational notification is advisory; durable reservation ownership remains authoritative.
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
            cancellationToken.ThrowIfCancellationRequested();
            // Operational notification is advisory; durable reservation ownership remains authoritative.
        }
    }
}
