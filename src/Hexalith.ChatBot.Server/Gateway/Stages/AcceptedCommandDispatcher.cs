using Hexalith.ChatBot.Server.Association.Participants;
using System.Diagnostics;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Adapters.AiProvider;
using Hexalith.ChatBot.Server.Adapters.Mailbox;
using Hexalith.ChatBot.Server.Adapters.Conversations;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Governance.Outbound;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Notifications;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Identity;

namespace Hexalith.ChatBot.Server.Gateway.Stages;

/// <summary>
/// Real EventStore dispatch behind the <see cref="ICommandDispatcher"/> seam. It routes an admitted command
/// into EventStore through the public gateway client — the durable segment of the spine
/// (<c>fine-idempotency → execute → persist → publish → project</c>) runs inside EventStore — and forwards
/// correlation + task provenance. <see cref="CommandGateway"/> remains the single caller of <see cref="DispatchAsync"/>.
/// </summary>
internal sealed class AcceptedCommandDispatcher(
    IEventStoreGatewayClient eventStore,
    IParticipantResolutionOrchestrator participantResolution,
    IAssociationScoringOrchestrator associationScoring,
    ISystemClock clock,
    IAiAssistanceProvider? aiAssistanceProvider = null,
    ICorrectionPropagationCoordinator? correctionPropagation = null,
    IIngestionBindingCoordinator? ingestionBinding = null,
    IApprovedAiActionCommandAllowlist? approvedAiActionAllowlist = null,
    IConversationWriter? conversationWriter = null,
    IOutboundMailboxSender? outboundMailboxSender = null,
    IOutboundChannelControlStateProvider? outboundChannelControlStateProvider = null,
    IOutboundChannelRateLimitProvider? outboundChannelRateLimitProvider = null,
    IOutboundChannelSendHistory? outboundChannelSendHistory = null,
    IChatBotMetrics? metrics = null,
    IChatBotAdmissionMarker? admissionMarker = null,
    ChatBotRequestAuthorizer? authorizer = null,
    AssociationPolicyResolver? associationPolicy = null,
    MailboxAssociationSourceReader? associationSource = null,
    IChatBotAdmissionEvidenceValidator? admissionEvidence = null,
    ChatBotAttemptRecorder? attempts = null,
    Adapters.Projects.IProjectDirectory? directory = null,
    ICorrectedContextReadinessPolicy? correctedContextReadiness = null,
    ICorrectionImpactInventory? correctionInventory = null,
    ICorrectionPropagationActivityCatalog? correctionCatalog = null,
    Microsoft.Extensions.Options.IOptions<CorrectionPropagationWorkflowOptions>? workflowOptions = null) : ICommandDispatcher
{
    // Story 8.2: always-on operational metrics seam. Defaults to no-op so existing call sites/tests keep working;
    // DI injects the real singleton in production.
    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;

    // FR74 outbound-channel control plane (Story 7.24). Defaults to the always-Active provider so existing call
    // sites/tests keep working; the durable projection of OutboundChannelDisabled into this provider is deferred.
    private readonly IOutboundChannelControlStateProvider _outboundChannelControlState =
        outboundChannelControlStateProvider ?? new AlwaysActiveOutboundChannelControlStateProvider();

    // FR74/FR75 outbound-channel rate-limit plane (Story 7.26). Two dedicated read-side seams — the configured budget
    // and the admitted-send history — both defaulting to no-op (always-unlimited / empty) so existing call sites/tests
    // keep working and behave identically until a tenant configures a limit. The durable projection of
    // OutboundChannelRateLimitConfigured and the increment-on-send history are deferred (read-side deferral); the
    // send-seam gate is wired and unit-tested with fakes. The dispatcher already holds an injected ISystemClock
    // (no new clock needed, unlike the 7.23 ParticipantAuthorizationStage), so the rolling-window math reuses it.
    private readonly IOutboundChannelRateLimitProvider _outboundChannelRateLimit =
        outboundChannelRateLimitProvider ?? new AlwaysUnlimitedOutboundChannelRateLimitProvider();
    private readonly IOutboundChannelSendHistory _outboundChannelSendHistory =
        outboundChannelSendHistory ?? new EmptyOutboundChannelSendHistory();

    // The EventStoreAggregate base deserializes the command payload with default (case-sensitive, PascalCase)
    // JsonSerializer options. The inbound wire body is camelCase, so we read it case-insensitively (web options)
    // and re-serialize PascalCase (default options) — otherwise the engine would fail to bind the payload.
    private static readonly JsonSerializerOptions ReadOptions = new(JsonSerializerDefaults.Web);

    public async ValueTask<ChatBotDispatchResult> DispatchAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Retained only as a source-compatible constructor seam for existing hosts/tests. Provider execution belongs
        // exclusively to AiExecutionCoordinator after Started is persisted.
        _ = aiAssistanceProvider;

        // Story 8.2: command-execution latency — duration from accepted to the dispatch result. Recorded on every
        // completion path (success or failure, AC1) via `finally` so a throwing dispatch still records latency while
        // the exception propagates unchanged — emission never alters control flow. A mailbox intake dispatch is
        // tagged with its own `message-intake` operation-class (ingestion latency) since the .Workers intake lane
        // cannot reference this internal .Server metrics seam, so the gateway dispatch is the in-bounds completion
        // point for ingestion timing.
        long startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            RequireCurrentAuthority(context);
            EventStoreDispatchPlan plan = await BuildPlanAsync(context, cancellationToken).ConfigureAwait(false);
            if (!await context.BindDispatchTargetAsync(plan.AggregateId, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The prepared dispatch target could not be durably bound.");
            }

            if (plan.Score is { } score)
            {
                plan = plan with { Payload = await BindScoreAsync(context, score, cancellationToken).ConfigureAwait(false) };
            }

            if (plan.Reprocess is { } reprocess)
            {
                (JsonElement reprocessPayload, DateTimeOffset reprocessCheckedAt) = await BindReprocessAsync(context, reprocess, cancellationToken).ConfigureAwait(false);
                plan = plan with { Payload = reprocessPayload, DecisionTime = reprocessCheckedAt };
            }

            if (plan.Decision is { } decision)
            {
                var binding = await BindDecisionAsync(context, decision, cancellationToken).ConfigureAwait(false);
                plan = plan with { Payload = binding.Payload, DecisionTime = binding.CheckedAt };
                if (binding.Manifest is { } manifest)
                {
                    CorrectionPropagationRetryProfile retryProfile = (workflowOptions?.Value ?? new CorrectionPropagationWorkflowOptions())
                        .ValidateAndResolveProfile();
                    string? authorityReference = context.Actor.Principal is ChatBotAuthorityPrincipal principal
                        && principal.ScoringAuthorityReferences is { Count: > 0 }
                        ? AssociationRoutingAudit.Digest(principal.ScoringAuthorityReferences)
                        : null;
                    string? policyVersion = context.AdmissionEnvelope?.PolicySnapshotId;

                    // Projects case resolution remains a retryable workflow activity after acceptance.
                    plan = plan with
                    {
                        CorrectionPropagation = new(manifest.TenantId, context.Actor.ActorId, manifest.AssociationId,
                            manifest.IntakeId, manifest.CorrectionId, manifest.WorkflowInstanceId, manifest.PriorProjectId,
                            manifest.CorrectedProjectId, manifest.SourceVersion, manifest.CorrelationId, manifest.StartedAtUtc,
                            manifest.EstimatedCompletionAtUtc, OperationId: manifest.OperationId)
                        {
                            ImpactManifest = manifest,
                            ExpectedRevision = manifest.SourceVersion - 1,
                            AuthorityReference = authorityReference,
                            PolicySnapshotVersion = policyVersion,
                            RetryProfileVersion = retryProfile.Version,
                            MaxAutomaticRetries = retryProfile.MaxAutomaticRetries,
                            InitialBackoff = retryProfile.InitialBackoff,
                            MaxBackoff = retryProfile.MaxBackoff,
                            ActivityLeaseDuration = retryProfile.ActivityLeaseDuration,
                            AdditionalTerminalReasons = retryProfile.AdditionalTerminalReasons.Count > 0
                                ? retryProfile.AdditionalTerminalReasons.Order(StringComparer.Ordinal).ToArray()
                                : null,
                        },
                    };
                }
                if (decision.Command is AssociateEmailToProject confirm)
                {
                    // The confirmation produces the Project item. A following note advances only the review cursor.
                    long version = decision.Revision!.Value + 1;
                    string tenant = context.TenantBinding.TenantId;
                    plan = plan with
                    {
                        IngestionBinding = new(tenant, decision.AssociationId, decision.IntakeId, confirm.ProjectId,
                            version, context.Submission.CorrelationId, DaprIngestionBindingCoordinator.WorkflowInstanceIdFor(
                                tenant, decision.AssociationId, decision.IntakeId, version)),
                    };
                }
            }

            // For EventStore-only effects, check readiness after the durable target bind.
            // Commands with an external writer check immediately before calling that writer.
            if (plan.ReadinessProject is { } project)
            {
                string reason = plan.CommandType is nameof(CaptureTaskIntent) or nameof(MarkTaskIntentDisposition)
                    ? TaskIntentReasonCodes.StaleCorrectedContext
                    : ChatBotRefusalReasonCodes.CorrectedContextInvalidated;
                await RequireCorrectedContextReadyAsync(context.TenantBinding.TenantId, project, cancellationToken, reason).ConfigureAwait(false);
            }

            SubmitCommandRequest request = new(
                MessageId: context.Submission.Request.CommandId,
                Tenant: context.TenantBinding.TenantId,
                Domain: ChatBotEventStore.DomainName,
                AggregateId: plan.AggregateId,
                CommandType: plan.CommandType,
                Payload: plan.Payload,
                CorrelationId: context.Submission.CorrelationId,
                Extensions: BuildExtensions(context, plan));

            // Planning can already have invoked a conversation or mailbox writer. Only when EventStore is the sole
            // external write attempted can its definitive refusal prove that nothing committed.
            bool writerAttemptedBeforeSubmission = context.ExternalEffectAttempted;
            RequireCurrentAuthority(context);
            context.MarkExternalEffectAttempted();
            try
            {
                _ = await eventStore.SubmitCommandAsync(request, cancellationToken).ConfigureAwait(false);
                context.MarkSdkSubmissionAccepted();
            }
            catch (Exception refusal) when (!writerAttemptedBeforeSubmission && EventStoreDefinitiveRefusal.IsDefinitive(refusal))
            {
                throw new CommandDefinitivelyRefusedException(refusal);
            }

            if (plan.CorrectionPropagation is not null && correctionPropagation?.IsReady is true)
            {
                await correctionPropagation
                    .StartAsync(plan.CorrectionPropagation with
                    {
                        OperationAcceptedAtUtc = context.PreparedAcceptedAt,
                        OperationClass = context.Idempotency?.OperationClass,
                    }, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (plan.IngestionBinding is not null && ingestionBinding?.IsReady is true)
            {
                await ingestionBinding
                    .StartAsync(plan.IngestionBinding, cancellationToken)
                    .ConfigureAwait(false);
            }

            return new ChatBotDispatchResult(context.PreparedAcceptedAt ?? clock.UtcNow.ToUniversalTime(), plan.AggregateId);
        }
        catch (Exception exception) when (
            exception is not (AssociationCommitRefusedException or ChatBotAuthorityLapsedException or CommandDispatchValidationException or MailboxAssociationContextUnavailableException)
            && (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            && !context.ExternalEffectAttempted)
        {
            throw new CommandNotSubmittedException(exception);
        }
        finally
        {
            RecordDispatchLatency(context, startTimestamp);
        }
    }

    private async ValueTask<JsonElement> BindScoreAsync(ChatBotGatewayContext context, ScoreMailboxMessageAssociation score,
        CancellationToken cancellationToken)
    {
        string tenant = context.TenantBinding.TenantId;
        string delivery = context.Submission.Request.CommandId;
        long expected = score.ExpectedRevision ?? 0;
        bool delayed = score.PendingOperationId is not null;
        bool pendingVerified = false;
        ChatBotProfileAdmissionEvidence? observed = null;
        string reason = ChatBotMessageCodes.AssociationStaleEvidence;
        try
        {
            if (context.ScoringPreparation is not { } prepared || score.Result is not { } result ||
                prepared.ScoreDigest != AssociationRoutingAudit.Digest(score) || score.AssociationId != context.PreparedAggregateId ||
                context.Actor.Principal is not ChatBotAuthorityPrincipal principal || context.AdmissionEnvelope is not { } envelope ||
                authorizer is null || admissionEvidence is null ||
                (delayed ? expected <= 0 || !ChatBotOperationId.TryParse(score.PendingOperationId, out _) : expected is not (0 or 1)))
            {
                throw new AssociationCommitRefusedException(reason);
            }

            if (!delayed && expected == 1)
            {
                GovernedOperationState? reprocessedState = associationSource is null
                    ? null
                    : await associationSource.ReadDecisionStateAsync(tenant, score.AssociationId, expected, cancellationToken).ConfigureAwait(false);
                if (reprocessedState is not { IsReprocessedReceived: true, AssociationLifecycleState: LifecycleState.Received })
                {
                    throw new AssociationCommitRefusedException(reason);
                }
            }

            AssociationRoutingAudit binding = new(score.PendingOperationId ?? delivery, delivery, tenant, context.Actor.ActorId,
                principal.Context.ActorClass, ChatBotSurfaceOrigins.ToWireValue(context.Submission.Origin),
                context.Submission.CorrelationId, expected, prepared.Source?.SourceVersion ?? 0, prepared.Source?.CaptureDigest,
                prepared.Policy is null ? null : AssociationRoutingAudit.PolicyFingerprint(prepared.Policy),
                prepared.Policy?.RequiredEvidence ?? [], prepared.ScoreDigest, AssociationRoutingAudit.ReasonFor(result),
                result.RoutingReason == AssociationRoutingAudit.PendingReason, prepared.OwnerConversationAmbiguous);
            // Complete the budgeted candidate lookups before obtaining the final commit proofs.
            // Even a timeout must pass current revision, policy, authority and atomic audit checks.
            observed = context.AdmissionEvidence;
            if (result.Outcome == AssociationScoringOutcome.AutoAssociated)
            {
                bool? verified = prepared.VerifyOwnerAsync is null ? false :
                    await prepared.VerifyOwnerAsync(RefreshCommitProofsAsync, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (verified == false || delayed && verified is null)
                {
                    throw new AssociationCommitRefusedException(reason);
                }

                if (verified is null)
                {
                    score = AssociationScoringOrchestrator.Review(score, context, prepared, clock.UtcNow, pending: true);
                    result = score.Result!;
                    binding = binding with { ScoreDigest = AssociationRoutingAudit.Digest(score), Pending = true, Reason = AssociationRoutingAudit.PendingReason };
                    context.ScoringPreparation = prepared with { ScoreDigest = binding.ScoreDigest, VerifyOwnerAsync = null };
                }
            }

            if (result.Outcome != AssociationScoringOutcome.AutoAssociated)
            {
                // A timed-out proposal has no authority to write. Validate the pending disposition independently.
                await RefreshCommitProofsAsync(cancellationToken).ConfigureAwait(false);
            }

            if (observed is null || principal.ScoringReceiptScope is not { Count: > 0 } scope)
            {
                throw new AssociationCommitRefusedException(reason);
            }

            binding = binding with { ScoringScopeDigest = AssociationRoutingAudit.Digest(scope) };
            string before = delayed ? "NeedsReview" : "Received";
            string after = result.Outcome == AssociationScoringOutcome.AutoAssociated ? "Associated" : "NeedsReview";
            context.SetAdmissionEnvelope(envelope with
            {
                ResourceId = score.AssociationId,
                PolicySnapshotId = score.ThresholdPolicy!.PolicyVersion,
                StateTransition = $"{before}->{after}",
                ReasonCode = binding.Reason,
                Outcome = binding.Pending ? "pending-review" : after,
                SourceEvidenceRefs = [
                    .. envelope.SourceEvidenceRefs,
                    .. principal.ScoringAuthorityReferences,
                    $"scoring-operation:{binding.OperationId}", $"revision:{expected}", $"capture:{binding.CaptureVersion}",
                    $"kernel:{result.KernelVersion}", $"score:{binding.ScoreDigest}",
                    .. score.DeterministicSignals.Select(signal => signal.EvidenceReference),
                ],
            });
            reason = ChatBotMessageCodes.AuditUnavailable;
            if (await admissionEvidence.ValidateAtomicParticipationAsync(context, cancellationToken).ConfigureAwait(false) is null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                reason = ChatBotMessageCodes.AssociationStaleEvidence;
                if (observed.ExpiresAt > clock.UtcNow)
                {
                    return binding.Bind(score);
                }
            }

            async Task RefreshCommitProofsAsync(CancellationToken token)
            {
                reason = ChatBotMessageCodes.AssociationStaleEvidence;
                string? refusal = await admissionEvidence.ValidateOperationAsync(context, token).ConfigureAwait(false);
                if (refusal is null or ChatBotMessageCodes.AssociationStaleEvidence)
                {
                    observed = context.AdmissionEvidence;
                }

                if (refusal is not null || observed is not { } proof || proof.CurrentRevision != expected ||
                    proof.TenantId != tenant || proof.ActorId != context.Actor.ActorId || proof.OperationId != delivery ||
                    proof.CommandType != nameof(ScoreMailboxMessageAssociation) || proof.Profile != context.AdmissionProfile ||
                    proof.ObservedAt > clock.UtcNow || proof.ExpiresAt <= clock.UtcNow ||
                    delayed && (associationSource is null || !await associationSource.IsPendingAsync(
                        score.AssociationId, score.IntakeId, binding, token).ConfigureAwait(false)) ||
                    !binding.Pending && prepared.Source is null)
                {
                    throw new AssociationCommitRefusedException(reason);
                }

                pendingVerified = delayed;
                if (prepared.Policy is null
                    ? delayed || result.Outcome != AssociationScoringOutcome.FailedClosed
                    : associationPolicy is null || await associationPolicy.ResolveAsync(tenant, token).ConfigureAwait(false) is not { } current ||
                        binding.PolicyDigest != AssociationRoutingAudit.PolicyFingerprint(current))
                {
                    throw new AssociationCommitRefusedException(reason);
                }

                reason = ChatBotAuthorizationReasonCodes.AuthorizationDenied;
                string[] projects = [.. prepared.RuleTargets, .. score.Candidates!.Select(candidate => candidate.ProjectId),
                    .. score.Exclusions!.Select(exclusion => exclusion.ProjectId),
                    .. (result.LearnedSignalEvaluations ?? []).Select(evaluation => evaluation.TargetProjectId).OfType<string>()];
                if (!await authorizer.RefreshAssociationAsync(principal, score.AssociationId, score.IntakeId,
                    projects, token).ConfigureAwait(false))
                {
                    throw new AssociationCommitRefusedException(reason);
                }
            }
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Dependency details may contain protected facts. Only the closed failure category leaves this boundary.
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (attempts is null || !await attempts.RecordAsync(
            reason == ChatBotMessageCodes.AssociationStaleEvidence ? ChatBotAttemptKind.InvalidTransition : ChatBotAttemptKind.AuthorizationDenial,
            context.Actor.RequestContext, nameof(ScoreMailboxMessageAssociation), reason, context.Submission.CorrelationId, cancellationToken,
            context.PreparedAggregateId, context.ScoringPreparation?.Policy?.Thresholds.PolicyVersion,
            AssociationRoutingAudit.AttemptEvidence(context, expected, observed, clock.UtcNow, pendingVerified),
            ChatBotOperationId.TryParse(delivery, out var operation) ? operation : null).ConfigureAwait(false))
        {
            reason = ChatBotMessageCodes.AuditUnavailable;
        }

        throw new AssociationCommitRefusedException(reason);
    }

    private void RequireCurrentAuthority(ChatBotGatewayContext context)
    {
        if (!context.ExternalEffectAttempted && context.Actor.Principal is Hexalith.ChatBot.Server.Authorization.ChatBotAuthorityPrincipal authority && !authority.IsCurrent(clock.UtcNow))
        {
            throw new ChatBotAuthorityLapsedException();
        }
    }

    private void RecordDispatchLatency(ChatBotGatewayContext context, long startTimestamp)
    {
        double milliseconds = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
        string tenantId = context.TenantBinding.TenantId;
        if (string.Equals(context.Submission.Request.CommandType, nameof(CaptureMailboxMessageIntake), StringComparison.Ordinal))
        {
            _metrics.RecordIngestionLatency(tenantId, milliseconds);
        }
        else
        {
            _metrics.RecordCommandExecutionLatency(tenantId, milliseconds);
        }
    }

    private async ValueTask<EventStoreDispatchPlan> BuildPlanAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        string commandType = context.Submission.Request.CommandType ?? string.Empty;
        JsonElement command = ToElement(context.Submission.Request.Command);

        if (string.Equals(commandType, nameof(GrantChatBotAuthority), StringComparison.Ordinal))
        {
            GrantChatBotAuthority grant = ReadPayload<GrantChatBotAuthority>(command);
            RequireAggregateIdentity(context, grant.AuthorityKey, "The authority grant command has an invalid aggregate identity.");
            return new EventStoreDispatchPlan(grant.AuthorityKey, commandType, JsonSerializer.SerializeToElement(grant));
        }

        if (string.Equals(commandType, nameof(RevokeChatBotAuthority), StringComparison.Ordinal))
        {
            RevokeChatBotAuthority revoke = ReadPayload<RevokeChatBotAuthority>(command);
            RequireAggregateIdentity(context, revoke.AuthorityKey, "The authority revocation command has an invalid aggregate identity.");
            return new EventStoreDispatchPlan(revoke.AuthorityKey, commandType, JsonSerializer.SerializeToElement(revoke));
        }

        if (string.Equals(commandType, nameof(RecordGovernedNote), StringComparison.Ordinal))
        {
            RecordGovernedNote note = ReadPayload<RecordGovernedNote>(command);
            RequireAggregateIdentity(context, note.NoteId, "The governed note command has an invalid aggregate identity.");

            // PascalCase payload (default options) so the case-sensitive aggregate engine round-trips it.
            JsonElement payload = JsonSerializer.SerializeToElement(note);
            return new EventStoreDispatchPlan(note.NoteId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(CaptureMailboxMessageIntake), StringComparison.Ordinal))
        {
            CaptureMailboxMessageIntake intake = ReadPayload<CaptureMailboxMessageIntake>(command);
            if (!MailboxMessageIntakeId.TryParse(intake.IntakeId, out _))
            {
                throw new CommandDispatchValidationException("The mailbox-intake command is missing its aggregate identity.");
            }

            if (intake.Source is null ||
                string.IsNullOrWhiteSpace(intake.Source.ProviderMessageId) ||
                string.IsNullOrWhiteSpace(intake.Source.MailboxId))
            {
                throw new CommandDispatchValidationException("The mailbox-intake command is missing its source identity.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(intake);
            return new EventStoreDispatchPlan(intake.IntakeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(RetryMailboxIntake), StringComparison.Ordinal))
        {
            RetryMailboxIntake retry = ReadPayload<RetryMailboxIntake>(command);
            Contracts.Recovery.RetryProfileSpecification intakeProfile =
                Contracts.Recovery.RetryProfileCatalog.GetBaseline(Contracts.Enums.RecoveryOperationFamily.MailboxIntake);
            if (!MailboxMessageIntakeId.TryParse(retry.RetryIntakeId, out MailboxMessageIntakeId retryId) || retryId.Value != retry.RetryIntakeId ||
                !MailboxMessageIntakeId.TryParse(retry.SourceIntakeId, out MailboxMessageIntakeId sourceId) || sourceId.Value != retry.SourceIntakeId ||
                retry.RetryIntakeId == retry.SourceIntakeId ||
                string.IsNullOrWhiteSpace(retry.MailboxId) ||
                string.IsNullOrWhiteSpace(retry.ProviderMessageId) ||
                retry.ExpectedRevision < 0 ||
                !string.Equals(retry.RetryProfileVersion, Contracts.Recovery.RetryProfileCatalog.VersionV1, StringComparison.Ordinal) ||
                !intakeProfile.RetryableReasonCodes.Contains(retry.FailureReasonCode))
            {
                throw new CommandDispatchValidationException("The mailbox-intake retry command is invalid or targets a non-retryable failure.");
            }

            RequireAggregateIdentity(context, retry.SourceIntakeId, "The mailbox-intake retry command must converge on the existing source intake identity.");
            JsonElement payload = JsonSerializer.SerializeToElement(retry);
            return new EventStoreDispatchPlan(retry.SourceIntakeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(ReprocessEmailAssociation), StringComparison.Ordinal))
        {
            ReprocessEmailAssociation reprocess = ReadPayload<ReprocessEmailAssociation>(command);
            if (!AssociationWorkflowId.TryParse(reprocess.PredecessorAssociationId, out AssociationWorkflowId predId) || predId.Value != reprocess.PredecessorAssociationId ||
                !AssociationWorkflowId.TryParse(reprocess.SuccessorAssociationId, out AssociationWorkflowId succId) || succId.Value != reprocess.SuccessorAssociationId ||
                !MailboxMessageIntakeId.TryParse(reprocess.IntakeId, out MailboxMessageIntakeId intakeId) || intakeId.Value != reprocess.IntakeId ||
                reprocess.PredecessorAssociationId == reprocess.SuccessorAssociationId ||
                reprocess.PredecessorAssociationId == reprocess.IntakeId ||
                reprocess.SuccessorAssociationId == reprocess.IntakeId ||
                !ChatBotOperationId.TryParse(reprocess.PredecessorDecisionEnvelopeId, out ChatBotOperationId predEnv) || predEnv.Value != reprocess.PredecessorDecisionEnvelopeId ||
                !ChatBotOperationId.TryParse(reprocess.DecisionSlotId, out ChatBotOperationId slotId) || slotId.Value != reprocess.DecisionSlotId ||
                reprocess.ExpectedRevision < 0 ||
                reprocess.SourceVersion < 1 ||
                string.IsNullOrWhiteSpace(reprocess.Reason) ||
                !GovernedOperationAggregate.TrySanitizeDecisionNote(reprocess.Reason, out _))
            {
                throw new CommandDispatchValidationException("Invalid association reprocess command.");
            }

            RequireAggregateIdentity(context, reprocess.SuccessorAssociationId, "The association reprocess command must target its declared successor workflow.");
            return new EventStoreDispatchPlan(reprocess.SuccessorAssociationId, commandType, default, Reprocess: reprocess);
        }

        if (string.Equals(commandType, nameof(ResolveMailboxMessageParticipants), StringComparison.Ordinal))
        {
            ResolveMailboxMessageParticipants commandPayload = ReadPayload<ResolveMailboxMessageParticipants>(command);
            if (!ParticipantResolutionId.TryParse(commandPayload.ResolutionId, out _) ||
                !MailboxMessageIntakeId.TryParse(commandPayload.IntakeId, out _))
            {
                throw new CommandDispatchValidationException("The participant-resolution command is missing its aggregate identity.");
            }

            RequireCurrentAuthority(context);
            ResolveMailboxMessageParticipants resolved = await participantResolution
                .ResolveAsync(commandPayload, context, cancellationToken)
                .ConfigureAwait(false);
            JsonElement payload = JsonSerializer.SerializeToElement(resolved);
            return new EventStoreDispatchPlan(resolved.ResolutionId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(MarkParticipantResolutionDisposition), StringComparison.Ordinal))
        {
            MarkParticipantResolutionDisposition disposition = ReadPayload<MarkParticipantResolutionDisposition>(command);
            if (!ParticipantResolutionMetadata.ValidWorkflow(disposition.ResolutionId) ||
                !ParticipantResolutionMetadata.ValidWorkflow(disposition.ParticipantWorkflowId) ||
                !ParticipantResolutionMetadata.Safe(disposition.SourceParticipantId) ||
                disposition.ExpectedRevision <= 0 ||
                disposition.Disposition is not (ParticipantResolutionStatus.Rejected or ParticipantResolutionStatus.Quarantined) ||
                !Enum.IsDefined(disposition.Reason))
            {
                throw new CommandDispatchValidationException("Invalid participant disposition.");
            }

            return new EventStoreDispatchPlan(disposition.ResolutionId, commandType, JsonSerializer.SerializeToElement(disposition));
        }

        if (string.Equals(commandType, nameof(ResumeParticipantResolutionReview), StringComparison.Ordinal))
        {
            ResumeParticipantResolutionReview resume = ReadPayload<ResumeParticipantResolutionReview>(command);
            RequireCurrentAuthority(context);
            ResumeParticipantResolutionReview prepared = await participantResolution.ResumeAsync(resume, context, cancellationToken).ConfigureAwait(false);
            return new EventStoreDispatchPlan(prepared.ResolutionId, commandType, JsonSerializer.SerializeToElement(prepared));
        }

        if (string.Equals(commandType, nameof(ScoreMailboxMessageAssociation), StringComparison.Ordinal))
        {
            ScoreMailboxMessageAssociation commandPayload = ReadPayload<ScoreMailboxMessageAssociation>(command);
            if (!AssociationWorkflowId.TryParse(commandPayload.AssociationId, out _) ||
                !MailboxMessageIntakeId.TryParse(commandPayload.IntakeId, out _))
            {
                throw new CommandDispatchValidationException("The association-scoring command is missing its aggregate identity.");
            }

            if (commandPayload.DeterministicSignals is null ||
                string.IsNullOrWhiteSpace(commandPayload.SourceMailboxId) ||
                string.IsNullOrWhiteSpace(commandPayload.SourceConversationId))
            {
                throw new CommandDispatchValidationException("The association-scoring command is missing its source locators or evidence nominations.");
            }

            RequireCurrentAuthority(context);
            ScoreMailboxMessageAssociation scored = await associationScoring
                .ScoreAsync(commandPayload, context, cancellationToken)
                .ConfigureAwait(false);
            return new EventStoreDispatchPlan(commandPayload.AssociationId, commandType, default, Score: scored);
        }

        if (string.Equals(commandType, nameof(SetAssociationConfidenceThresholds), StringComparison.Ordinal))
        {
            SetAssociationConfidenceThresholds commandPayload = ReadPayload<SetAssociationConfidenceThresholds>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.PolicyId) ||
                string.IsNullOrWhiteSpace(commandPayload.PolicyVersion))
            {
                throw new CommandDispatchValidationException("The association-threshold command is missing its aggregate identity.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload with { ChangedAt = clock.UtcNow });
            return new EventStoreDispatchPlan(commandPayload.PolicyId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitTenantPolicyChange), StringComparison.Ordinal))
        {
            SubmitTenantPolicyChange commandPayload = ReadPayload<SubmitTenantPolicyChange>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.PolicyChangeId) ||
                !TenantPolicySchema.Validate(commandPayload.ChangeSet).IsValid)
            {
                throw new CommandDispatchValidationException("The tenant-policy change command is missing valid policy metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.PolicyChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(ApproveTenantPolicyChange), StringComparison.Ordinal))
        {
            ApproveTenantPolicyChange commandPayload = ReadPayload<ApproveTenantPolicyChange>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.PolicyChangeId) ||
                string.Equals(commandPayload.RequesterRef, commandPayload.ApproverRef, StringComparison.Ordinal))
            {
                throw new CommandDispatchValidationException("The tenant-policy approval command is missing valid approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.PolicyChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitNotificationRoutingChange), StringComparison.Ordinal))
        {
            SubmitNotificationRoutingChange commandPayload = ReadPayload<SubmitNotificationRoutingChange>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.RoutingChangeId) ||
                !NotificationRoutingSchema.Validate(commandPayload.ChangeSet).IsValid)
            {
                throw new CommandDispatchValidationException("The notification-routing change command is missing valid routing metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.RoutingChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitMailboxSourceDisable), StringComparison.Ordinal))
        {
            SubmitMailboxSourceDisable commandPayload = ReadPayload<SubmitMailboxSourceDisable>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.DisableChangeId) ||
                string.IsNullOrWhiteSpace(commandPayload.MailboxSourceRef))
            {
                throw new CommandDispatchValidationException("The mailbox-source disable command is missing valid disable metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.DisableChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(ApproveMailboxSourceDisable), StringComparison.Ordinal))
        {
            ApproveMailboxSourceDisable commandPayload = ReadPayload<ApproveMailboxSourceDisable>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.DisableChangeId) ||
                string.Equals(commandPayload.RequesterRef, commandPayload.ApproverRef, StringComparison.Ordinal))
            {
                throw new CommandDispatchValidationException("The mailbox-source disable approval command is missing valid approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.DisableChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitServiceClientDisable), StringComparison.Ordinal))
        {
            SubmitServiceClientDisable commandPayload = ReadPayload<SubmitServiceClientDisable>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.DisableChangeId) ||
                string.IsNullOrWhiteSpace(commandPayload.ServiceClientRef))
            {
                throw new CommandDispatchValidationException("The service-client disable command is missing valid disable metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.DisableChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(ApproveServiceClientDisable), StringComparison.Ordinal))
        {
            ApproveServiceClientDisable commandPayload = ReadPayload<ApproveServiceClientDisable>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.DisableChangeId) ||
                string.Equals(commandPayload.RequesterRef, commandPayload.ApproverRef, StringComparison.Ordinal))
            {
                throw new CommandDispatchValidationException("The service-client disable approval command is missing valid approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.DisableChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitAiActorDisable), StringComparison.Ordinal))
        {
            SubmitAiActorDisable commandPayload = ReadPayload<SubmitAiActorDisable>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.DisableChangeId) ||
                string.IsNullOrWhiteSpace(commandPayload.AiActorRef))
            {
                throw new CommandDispatchValidationException("The AI-actor disable command is missing valid disable metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.DisableChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(ApproveAiActorDisable), StringComparison.Ordinal))
        {
            ApproveAiActorDisable commandPayload = ReadPayload<ApproveAiActorDisable>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.DisableChangeId) ||
                string.Equals(commandPayload.RequesterRef, commandPayload.ApproverRef, StringComparison.Ordinal))
            {
                throw new CommandDispatchValidationException("The AI-actor disable approval command is missing valid approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.DisableChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitCommandCapabilityDisable), StringComparison.Ordinal))
        {
            SubmitCommandCapabilityDisable commandPayload = ReadPayload<SubmitCommandCapabilityDisable>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.DisableChangeId) ||
                string.IsNullOrWhiteSpace(commandPayload.CommandCapabilityRef))
            {
                throw new CommandDispatchValidationException("The command-capability disable command is missing valid disable metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.DisableChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(ApproveCommandCapabilityDisable), StringComparison.Ordinal))
        {
            ApproveCommandCapabilityDisable commandPayload = ReadPayload<ApproveCommandCapabilityDisable>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.DisableChangeId) ||
                string.Equals(commandPayload.RequesterRef, commandPayload.ApproverRef, StringComparison.Ordinal))
            {
                throw new CommandDispatchValidationException("The command-capability disable approval command is missing valid approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.DisableChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitOutboundChannelDisable), StringComparison.Ordinal))
        {
            SubmitOutboundChannelDisable commandPayload = ReadPayload<SubmitOutboundChannelDisable>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.DisableChangeId) ||
                string.IsNullOrWhiteSpace(commandPayload.OutboundChannelRef))
            {
                throw new CommandDispatchValidationException("The outbound-channel disable command is missing valid disable metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.DisableChangeId, commandType, payload);
        }

        // Defense-in-depth distinct-approver guard mirroring the ApproveCommandCapabilityDisable guard above: the
        // approver must be a different person from the proposer. Re-checked here even though the gateway validator and
        // the aggregate also enforce it (the two-person rule is enforced three times for the 7.18–7.24 disable cells).
        if (string.Equals(commandType, nameof(ApproveOutboundChannelDisable), StringComparison.Ordinal))
        {
            ApproveOutboundChannelDisable commandPayload = ReadPayload<ApproveOutboundChannelDisable>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.DisableChangeId) ||
                string.Equals(commandPayload.RequesterRef, commandPayload.ApproverRef, StringComparison.Ordinal))
            {
                throw new CommandDispatchValidationException("The outbound-channel disable approval command is missing valid approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.DisableChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitOutboundChannelQuarantine), StringComparison.Ordinal))
        {
            SubmitOutboundChannelQuarantine commandPayload = ReadPayload<SubmitOutboundChannelQuarantine>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.QuarantineChangeId) ||
                string.IsNullOrWhiteSpace(commandPayload.OutboundChannelRef))
            {
                throw new CommandDispatchValidationException("The outbound-channel quarantine command is missing valid quarantine metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.QuarantineChangeId, commandType, payload);
        }

        // Defense-in-depth distinct-approver guard mirroring the ApproveOutboundChannelDisable guard above (Story 7.25):
        // the approver must be a different person from the proposer. Re-checked here even though the gateway validator
        // and the aggregate also enforce it (the two-person rule is enforced three times for the 7.18–7.25 disable/
        // quarantine cells).
        if (string.Equals(commandType, nameof(ApproveOutboundChannelQuarantine), StringComparison.Ordinal))
        {
            ApproveOutboundChannelQuarantine commandPayload = ReadPayload<ApproveOutboundChannelQuarantine>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.QuarantineChangeId) ||
                string.Equals(commandPayload.RequesterRef, commandPayload.ApproverRef, StringComparison.Ordinal))
            {
                throw new CommandDispatchValidationException("The outbound-channel quarantine approval command is missing valid approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.QuarantineChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitCommandCapabilityQuarantine), StringComparison.Ordinal))
        {
            SubmitCommandCapabilityQuarantine commandPayload = ReadPayload<SubmitCommandCapabilityQuarantine>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.QuarantineChangeId) ||
                string.IsNullOrWhiteSpace(commandPayload.CommandCapabilityRef))
            {
                throw new CommandDispatchValidationException("The command-capability quarantine command is missing valid quarantine metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.QuarantineChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(ApproveCommandCapabilityQuarantine), StringComparison.Ordinal))
        {
            ApproveCommandCapabilityQuarantine commandPayload = ReadPayload<ApproveCommandCapabilityQuarantine>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.QuarantineChangeId) ||
                string.Equals(commandPayload.RequesterRef, commandPayload.ApproverRef, StringComparison.Ordinal))
            {
                throw new CommandDispatchValidationException("The command-capability quarantine approval command is missing valid approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.QuarantineChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitAiActorQuarantine), StringComparison.Ordinal))
        {
            SubmitAiActorQuarantine commandPayload = ReadPayload<SubmitAiActorQuarantine>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.QuarantineChangeId) ||
                string.IsNullOrWhiteSpace(commandPayload.AiActorRef))
            {
                throw new CommandDispatchValidationException("The AI-actor quarantine command is missing valid quarantine metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.QuarantineChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(ApproveAiActorQuarantine), StringComparison.Ordinal))
        {
            ApproveAiActorQuarantine commandPayload = ReadPayload<ApproveAiActorQuarantine>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.QuarantineChangeId) ||
                string.Equals(commandPayload.RequesterRef, commandPayload.ApproverRef, StringComparison.Ordinal))
            {
                throw new CommandDispatchValidationException("The AI-actor quarantine approval command is missing valid approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.QuarantineChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitServiceClientQuarantine), StringComparison.Ordinal))
        {
            SubmitServiceClientQuarantine commandPayload = ReadPayload<SubmitServiceClientQuarantine>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.QuarantineChangeId) ||
                string.IsNullOrWhiteSpace(commandPayload.ServiceClientRef))
            {
                throw new CommandDispatchValidationException("The service-client quarantine command is missing valid quarantine metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.QuarantineChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(ApproveServiceClientQuarantine), StringComparison.Ordinal))
        {
            ApproveServiceClientQuarantine commandPayload = ReadPayload<ApproveServiceClientQuarantine>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.QuarantineChangeId) ||
                string.Equals(commandPayload.RequesterRef, commandPayload.ApproverRef, StringComparison.Ordinal))
            {
                throw new CommandDispatchValidationException("The service-client quarantine approval command is missing valid approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.QuarantineChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(SubmitMailboxSourceQuarantine), StringComparison.Ordinal))
        {
            SubmitMailboxSourceQuarantine commandPayload = ReadPayload<SubmitMailboxSourceQuarantine>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.QuarantineChangeId) ||
                string.IsNullOrWhiteSpace(commandPayload.MailboxSourceRef))
            {
                throw new CommandDispatchValidationException("The mailbox-source quarantine command is missing valid quarantine metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.QuarantineChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(ApproveMailboxSourceQuarantine), StringComparison.Ordinal))
        {
            ApproveMailboxSourceQuarantine commandPayload = ReadPayload<ApproveMailboxSourceQuarantine>(command);
            if (string.IsNullOrWhiteSpace(commandPayload.QuarantineChangeId) ||
                string.Equals(commandPayload.RequesterRef, commandPayload.ApproverRef, StringComparison.Ordinal))
            {
                throw new CommandDispatchValidationException("The mailbox-source quarantine approval command is missing valid approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(commandPayload);
            return new EventStoreDispatchPlan(commandPayload.QuarantineChangeId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(RequestFailedWorkflowRetry), StringComparison.Ordinal))
        {
            RequestFailedWorkflowRetry retry = ReadPayload<RequestFailedWorkflowRetry>(command);
            if (string.IsNullOrWhiteSpace(retry.RetryId) ||
                string.IsNullOrWhiteSpace(retry.FailedEventId) ||
                string.IsNullOrWhiteSpace(retry.FailedOperationClass) ||
                string.IsNullOrWhiteSpace(retry.FailureReasonCode) ||
                retry.ExpectedFailedSourceVersion <= 0)
            {
                throw new CommandDispatchValidationException("The workflow-retry command is missing its retry metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(retry);
            return new EventStoreDispatchPlan(retry.RetryId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(RecordProjectConversationMessage), StringComparison.Ordinal))
        {
            RecordProjectConversationMessage append = ReadPayload<RecordProjectConversationMessage>(command);
            if (string.IsNullOrWhiteSpace(append.ProjectId) ||
                string.IsNullOrWhiteSpace(append.MessageId) ||
                string.IsNullOrWhiteSpace(append.TextFingerprint) ||
                append.TextLength <= 0 ||
                string.IsNullOrWhiteSpace(append.CorrelationId))
            {
                throw new CommandDispatchValidationException("The project conversation message append command is missing valid metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(append);
            // Every project-conversation mutation shares one aggregate. Routing each message by its own message id
            // made the version check meaningless across participants and left a later Stop command unable to observe
            // the generation it targeted.
            return new EventStoreDispatchPlan(append.ProjectId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(CancelAiResponseGeneration), StringComparison.Ordinal))
        {
            CancelAiResponseGeneration cancel = ReadPayload<CancelAiResponseGeneration>(command);
            if (string.IsNullOrWhiteSpace(cancel.ProjectId) ||
                string.IsNullOrWhiteSpace(cancel.ConversationId) ||
                string.IsNullOrWhiteSpace(cancel.ResponseId) ||
                string.IsNullOrWhiteSpace(cancel.GenerationId) ||
                string.IsNullOrWhiteSpace(cancel.CancellationId) ||
                string.IsNullOrWhiteSpace(cancel.CorrelationId))
            {
                throw new CommandDispatchValidationException("The AI response cancellation command is missing valid metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(cancel);
            // Stop must enter the exact aggregate stream that persisted Started. ConversationId carries that
            // lifecycle-owner identity from the authoritative progress row; ProjectId is only display/query scope.
            return new EventStoreDispatchPlan(cancel.ConversationId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(ProposeAIAction), StringComparison.Ordinal))
        {
            ProposeAIAction proposal = ReadPayload<ProposeAIAction>(command);
            if (string.IsNullOrWhiteSpace(proposal.ProjectId) ||
                string.IsNullOrWhiteSpace(proposal.TaskIntentId) ||
                string.IsNullOrWhiteSpace(proposal.SourceMessageId))
            {
                throw new CommandDispatchValidationException("The AI action proposal command is missing its source identity.");
            }

            if (context.RiskClassification?.Record is null)
            {
                throw new InvalidOperationException("The AI action proposal command is missing its classification metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(proposal with { RiskClassification = context.RiskClassification.Record });
            return new EventStoreDispatchPlan(proposal.StateOwnerAggregateId ?? proposal.ProjectId, commandType, payload, ReadinessProject: proposal.ProjectId);
        }

        if (string.Equals(commandType, nameof(ExecuteLowRiskAIAssistance), StringComparison.Ordinal))
        {
            ExecuteLowRiskAIAssistance execution = ReadPayload<ExecuteLowRiskAIAssistance>(command);
            if (string.IsNullOrWhiteSpace(execution.ProjectId) ||
                string.IsNullOrWhiteSpace(execution.ExecutionId) ||
                string.IsNullOrWhiteSpace(execution.ProposalId) ||
                string.IsNullOrWhiteSpace(execution.ContextPackageId))
            {
                throw new CommandDispatchValidationException("The low-risk AI assistance execution command is missing its identities.");
            }

            if (context.RiskClassification?.Record is null ||
                context.ApprovalResult?.Kind is not ChatBotApprovalResultKind.AllowedLowRiskExecution)
            {
                throw new InvalidOperationException("The low-risk AI assistance execution command is missing trusted admission metadata.");
            }

            string policySnapshotId = context.ApprovalResult.PolicySnapshotId ?? execution.PolicySnapshotId ?? "unavailable";
            // Provider invocation belongs to the persisted-event coordinator after Started commits.
            ExecuteLowRiskAIAssistance enriched = execution with
            {
                PolicySnapshotId = policySnapshotId,
                RiskClassification = context.RiskClassification.Record,
                ExecutionRecord = null,
            };
            JsonElement payload = JsonSerializer.SerializeToElement(enriched);
            return new EventStoreDispatchPlan(enriched.StateOwnerAggregateId ?? enriched.ProjectId, commandType, payload, ReadinessProject: execution.ProjectId);
        }

        if (string.Equals(commandType, nameof(DecideAiActionApproval), StringComparison.Ordinal))
        {
            DecideAiActionApproval decision = ReadPayload<DecideAiActionApproval>(command);
            if (string.IsNullOrWhiteSpace(decision.ProjectId) ||
                string.IsNullOrWhiteSpace(decision.ApprovalId) ||
                string.IsNullOrWhiteSpace(decision.ProposalId) ||
                string.IsNullOrWhiteSpace(decision.SourceMessageId) ||
                string.IsNullOrWhiteSpace(decision.DecisionId) ||
                decision.ExpectedApprovalSourceVersion <= 0 ||
                string.IsNullOrWhiteSpace(decision.CorrelationId) ||
                string.IsNullOrWhiteSpace(decision.RationaleRedactionState) ||
                string.IsNullOrWhiteSpace(decision.SchemaVersion))
            {
                throw new CommandDispatchValidationException("The AI action approval decision command is missing valid decision metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(decision);
            return new EventStoreDispatchPlan(decision.StateOwnerAggregateId ?? decision.ProjectId, commandType, payload,
                ReadinessProject: decision.Decision == ApprovalDecisionKind.Approve ? decision.ProjectId : null);
        }

        if (string.Equals(commandType, nameof(ExecuteApprovedAIAction), StringComparison.Ordinal))
        {
            ExecuteApprovedAIAction execution = ReadPayload<ExecuteApprovedAIAction>(command);
            IApprovedAiActionCommandAllowlist allowlist = approvedAiActionAllowlist
                ?? new ApprovedAiActionCommandAllowlist();
            if (string.IsNullOrWhiteSpace(execution.ExecutionId) ||
                string.IsNullOrWhiteSpace(execution.ProposalId) ||
                string.IsNullOrWhiteSpace(execution.ApprovalId) ||
                string.IsNullOrWhiteSpace(execution.SourceMessageId) ||
                string.IsNullOrWhiteSpace(execution.CommandName))
            {
                throw new CommandDispatchValidationException("The approved AI action execution command is missing valid command metadata.");
            }

            if (!allowlist.IsAllowed(execution.CommandName, execution.CommandAllowlistVersion))
            {
                throw new InvalidOperationException("The approved AI action execution command is missing trusted allowlist metadata.");
            }

            await RequireCorrectedContextReadyAsync(context.TenantBinding.TenantId, execution.ProjectId, cancellationToken).ConfigureAwait(false);
            IConversationWriter writer = conversationWriter
                ?? throw new InvalidOperationException("The conversation writer is not configured.");
            string policySnapshotId = execution.PolicySnapshotId ?? "unavailable";
            string auditOperationId = $"audit:{execution.ExecutionId}";
            RequireCurrentAuthority(context);
            context.MarkExternalEffectAttempted();
            ConversationAppendResult append = await writer
                .PrepareAppendConversationMessageAsync(
                    new ApprovedAiConversationAppendRequest(
                        context.TenantBinding.TenantId,
                        execution.ProjectId,
                        execution.RequesterId,
                        execution.ProposalId,
                        execution.ApprovalId,
                        execution.ExecutionId,
                        execution.SourceMessageId,
                        execution.SourceConversationItemId,
                        execution.CommandName,
                        execution.CommandAllowlistVersion,
                        policySnapshotId,
                        context.Submission.CorrelationId,
                        auditOperationId),
                    cancellationToken)
                .ConfigureAwait(false);

            ApprovedAiActionExecutionRecord record = new(
                execution.ExecutionId,
                execution.ProposalId,
                execution.ApprovalId,
                execution.CommandName,
                execution.CommandAllowlistVersion,
                append.Outcome,
                clock.UtcNow,
                auditOperationId,
                append.AuditStatus,
                context.Submission.CorrelationId,
                append.GeneratedContentVisibility,
                append.SafeNextAction,
                append.FailureCode,
                append.Retryability,
                execution.RedactionState,
                execution.RetentionClass);

            JsonElement payload = JsonSerializer.SerializeToElement(execution with
            {
                PolicySnapshotId = policySnapshotId,
                ExecutionRecord = record,
            });
            return new EventStoreDispatchPlan(execution.StateOwnerAggregateId ?? execution.ProjectId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(MarkAiActionProposalInvalidatedByCorrection), StringComparison.Ordinal))
        {
            MarkAiActionProposalInvalidatedByCorrection invalidation = ReadPayload<MarkAiActionProposalInvalidatedByCorrection>(command);
            if (string.IsNullOrWhiteSpace(invalidation.ProposalId) ||
                string.IsNullOrWhiteSpace(invalidation.SourceMessageId) ||
                string.IsNullOrWhiteSpace(invalidation.AssociationId) ||
                string.IsNullOrWhiteSpace(invalidation.CorrectionId))
            {
                throw new CommandDispatchValidationException("The AI action proposal invalidation command is missing correction lineage metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(invalidation);
            return new EventStoreDispatchPlan(invalidation.StateOwnerAggregateId ?? invalidation.ProjectId, commandType, payload);
        }

        if (string.Equals(commandType, nameof(CreateOutboundDraft), StringComparison.Ordinal))
        {
            CreateOutboundDraft draft = ReadPayload<CreateOutboundDraft>(command);
            if (string.IsNullOrWhiteSpace(draft.DraftId) ||
                string.IsNullOrWhiteSpace(draft.ProjectId) ||
                string.IsNullOrWhiteSpace(draft.RequesterId) ||
                string.IsNullOrWhiteSpace(draft.PolicySnapshotId) ||
                draft.GovernedContent is null)
            {
                throw new CommandDispatchValidationException("The outbound draft creation command is missing governed draft metadata.");
            }

            var classification = OutboundDraftAuthorityEvaluator.Classify(draft, context.Actor.Principal, context.TenantBinding.TenantId);
            if (classification.DenialReason is not null ||
                draft.SenderAuthorityClass is not SenderAuthorityClass.DraftOnly)
            {
                throw new InvalidOperationException("The outbound draft creation command is missing trusted draft-only authority.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(draft);
            return new EventStoreDispatchPlan(draft.DraftId, commandType, payload, ReadinessProject: draft.ProjectId);
        }

        if (string.Equals(commandType, nameof(RequestOutboundSendApproval), StringComparison.Ordinal))
        {
            RequestOutboundSendApproval request = ReadPayload<RequestOutboundSendApproval>(command);
            if (string.IsNullOrWhiteSpace(request.ApprovalId) ||
                string.IsNullOrWhiteSpace(request.DraftId) ||
                string.IsNullOrWhiteSpace(request.ProjectId) ||
                request.ContentSnapshot is null)
            {
                throw new CommandDispatchValidationException("The outbound approval request command is missing approval metadata.");
            }

            JsonElement payload = JsonSerializer.SerializeToElement(request);
            return new EventStoreDispatchPlan(request.DraftId, commandType, payload, ReadinessProject: request.ProjectId);
        }

        if (string.Equals(commandType, nameof(DecideOutboundApproval), StringComparison.Ordinal))
        {
            DecideOutboundApproval decision = ReadPayload<DecideOutboundApproval>(command);
            if (string.IsNullOrWhiteSpace(decision.ApprovalId) ||
                string.IsNullOrWhiteSpace(decision.DraftId) ||
                string.IsNullOrWhiteSpace(decision.ProjectId) ||
                string.IsNullOrWhiteSpace(decision.DecisionId) ||
                decision.ExpectedApprovalSourceVersion <= 0)
            {
                throw new CommandDispatchValidationException("The outbound approval decision command is missing decision metadata.");
            }


            JsonElement payload = JsonSerializer.SerializeToElement(decision);
            return new EventStoreDispatchPlan(decision.DraftId, commandType, payload,
                ReadinessProject: decision.Decision == ApprovalDecisionKind.Approve ? decision.ProjectId : null);
        }

        if (string.Equals(commandType, nameof(ExecuteApprovedOutboundDraft), StringComparison.Ordinal))
        {
            ExecuteApprovedOutboundDraft send = ReadPayload<ExecuteApprovedOutboundDraft>(command);
            if (string.IsNullOrWhiteSpace(send.SendId) ||
                string.IsNullOrWhiteSpace(send.DraftId) ||
                string.IsNullOrWhiteSpace(send.ApprovalId) ||
                string.IsNullOrWhiteSpace(send.SendActorId) ||
                send.ExpectedApprovalSourceVersion <= 0 ||
                send.ExpectedDraftSourceVersion <= 0)
            {
                throw new CommandDispatchValidationException("The outbound send command is missing valid send metadata.");
            }

            SenderAuthorityClassificationResult authority = OutboundSendAuthorityEvaluator.Classify(
                send,
                context.Actor.Principal,
                context.TenantBinding.TenantId,
                context.ServiceClientGrantEvidence);
            if (authority.DenialReason is not null)
            {
                throw new InvalidOperationException("The outbound send command is missing trusted send authority.");
            }

            await RequireCorrectedContextReadyAsync(context.TenantBinding.TenantId, send.ProjectId, cancellationToken).ConfigureAwait(false);

            // Story 7.24/7.25 FR74 outbound-channel control enforcement — the key send-seam divergence. This is the only
            // place the channel ref (AdapterRef) and the authenticated TenantBinding meet immediately before the
            // external adapter call, so it is the precise fail-closed point for a channel-subject control. Run it
            // AFTER the trusted-metadata validation + authority Classify but BEFORE sender.SendAsync. Fetch the control
            // state ONCE and switch on the result (Story 7.25 extends the 7.24 single-read check): if the channel is
            // Disabled, mark the send "blocked"; if Quarantined, mark it "quarantined" (a distinct non-"sent" token).
            // Either way skip the adapter call entirely so the aggregate's AdapterStatus != "sent" → RejectOutboundSend
            // path records a fail-closed rejected-send outcome (outbound_channel_disabled / outbound_channel_quarantined).
            // No external message is dispatched to the adapter while the channel is controlled.
            OutboundChannelControlState channelState = await _outboundChannelControlState
                .GetControlStateAsync(context.TenantBinding.TenantId, send.AdapterRef, cancellationToken)
                .ConfigureAwait(false);
            string? controlledAdapterStatus = channelState switch
            {
                OutboundChannelControlState.Disabled => "blocked",
                OutboundChannelControlState.Quarantined => "quarantined",
                _ => null,
            };

            // Story 7.26: the outbound-channel rate-limit is the LAST gate of the send seam — it runs ONLY when the
            // control-state switch above returned Active (controlledAdapterStatus is null), so a Disabled/Quarantined
            // channel keeps its precise control-state reason and rate-limit never masks a control-state denial (the
            // 7.23 "final gate" doctrine relocated to the send seam). When a budget is configured for this
            // (tenant × channel), count the admitted sends in the trailing window (server-measured UTC age against the
            // dispatcher's injected clock) and, when count >= the effective budget, mark the send "rate-limited" (a
            // distinct non-"sent" token). The block below then skips sender.SendAsync entirely, so the aggregate's
            // AdapterStatus != "sent" → RejectOutboundSend path records a fail-closed rejected-send outcome with the
            // outbound_channel_rate_limited reason and NO external message leaves the boundary while over budget. Each
            // (tenant × channel) budget + counter is independent (NFR30 isolation); an out-of-bounds configured budget
            // falls back to the safe default (EffectiveBudget), never raising the cap. Reads only the safe channel ref
            // + tenant — never credentials/recipient addresses/message content.
            bool recordOutboundSend = false;
            if (controlledAdapterStatus is null)
            {
                OutboundChannelRateLimitState? rateLimit = await _outboundChannelRateLimit
                    .GetRateLimitAsync(context.TenantBinding.TenantId, send.AdapterRef, cancellationToken)
                    .ConfigureAwait(false);
                if (rateLimit is not null)
                {
                    IReadOnlyList<DateTimeOffset> recentSends = await _outboundChannelSendHistory
                        .GetRecentSendsAsync(context.TenantBinding.TenantId, send.AdapterRef, cancellationToken)
                        .ConfigureAwait(false);
                    int windowCount = NotificationThrottleEvaluator.CountInTrailingWindow(
                        recentSends, clock.UtcNow, rateLimit.WindowDuration);
                    if (windowCount >= rateLimit.EffectiveBudget)
                    {
                        controlledAdapterStatus = "rate-limited";
                    }

                    recordOutboundSend = true;
                }
            }

            if (controlledAdapterStatus is not null)
            {
                JsonElement blockedPayload = JsonSerializer.SerializeToElement(send with
                {
                    AuthorityResult = authority,
                    AdapterStatus = controlledAdapterStatus,
                    AdapterRef = send.AdapterRef,
                });
                return new EventStoreDispatchPlan(send.DraftId, commandType, blockedPayload);
            }

            IOutboundMailboxSender sender = outboundMailboxSender
                ?? throw new InvalidOperationException("The outbound mailbox sender is not configured.");
            await RequireCorrectedContextReadyAsync(context.TenantBinding.TenantId, send.ProjectId, cancellationToken).ConfigureAwait(false);
            RequireCurrentAuthority(context);
            context.MarkExternalEffectAttempted();
            OutboundMailboxSendResult adapterResult = await sender
                .SendAsync(
                    new OutboundMailboxSendRequest(
                        context.TenantBinding.TenantId,
                        send.ProjectId,
                        send.DraftId,
                        send.ApprovalId,
                        send.SendId,
                        send.RequesterId,
                        send.SendActorId,
                        send.SenderAuthorityClass,
                        send.AdapterMode,
                        context.Submission.CorrelationId,
                        // Story 9.4 (FR95a): carry the immutable replay marker from the submission into the send request
                        // so the test-mode adapter records it on the outbound-trace record. For a production tenant this
                        // is null (and the production sender ignores it); the marker keeps audit and trace consistent.
                        context.Submission.ReplayRunId),
                    cancellationToken)
                .ConfigureAwait(false);

            if (recordOutboundSend && string.Equals(adapterResult.AdapterStatus, "sent", StringComparison.Ordinal))
            {
                await _outboundChannelSendHistory
                    .RecordSendAsync(context.TenantBinding.TenantId, send.AdapterRef, clock.UtcNow, cancellationToken)
                    .ConfigureAwait(false);
            }

            JsonElement payload = JsonSerializer.SerializeToElement(send with
            {
                AuthorityResult = authority,
                AdapterStatus = adapterResult.AdapterStatus,
                AdapterRef = adapterResult.AdapterRef,
            });
            return new EventStoreDispatchPlan(send.DraftId, commandType, payload);
        }

        if (AssociationDecisionInput.Supports(commandType))
        {
            AssociationDecisionInput decision;
            try
            {
                decision = AssociationDecisionInput.Parse(commandType, command);
            }
            catch (JsonException exception)
            {
                throw new CommandDispatchValidationException("Invalid association decision.", exception);
            }

            return new EventStoreDispatchPlan(decision.AssociationId, commandType, default, Decision: decision);
        }

        if (commandType is nameof(CaptureTaskIntent) or nameof(MarkTaskIntentDisposition))
        {
            string project = commandType == nameof(CaptureTaskIntent)
                ? ReadPayload<CaptureTaskIntent>(command).ProjectId
                : ReadPayload<MarkTaskIntentDisposition>(command).ProjectId;
            if (string.IsNullOrWhiteSpace(project))
            {
                throw new CommandDispatchValidationException("A current Project is required.");
            }

            return new EventStoreDispatchPlan(context.Submission.Request.CommandId, commandType, command, ReadinessProject: project);
        }

        // Production fallback target: every allowlisted command without an established canonical mapping in
        // ChatBotCanonicalDispatchTarget (for example SubmitServiceClientRateLimit and AssignTenantAdminRole) dispatches
        // to the caller's CommandId stream here. ChatBotRequestAuthorizer therefore requires exact current ChatBot
        // `operation` owner evidence for that stream (its fallbackAggregateId check) before admission; neither this
        // branch nor that check is dead code. Bootstrap tests also reach it through a permissive allowlist.
        return new EventStoreDispatchPlan(context.Submission.Request.CommandId, commandType, command);
    }

    private static JsonElement ToElement(object? command)
        => command is JsonElement element
            ? element
            : JsonSerializer.SerializeToElement(command, ReadOptions);

    private static T ReadPayload<T>(JsonElement command)
        where T : class
    {
        const string message = "The command payload could not be read.";
        if (command.ValueKind != JsonValueKind.Object)
        {
            throw new CommandDispatchValidationException(message);
        }

        try
        {
            return command.Deserialize<T>(ReadOptions)
                ?? throw new CommandDispatchValidationException(message);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException)
        {
            throw new CommandDispatchValidationException(message, exception);
        }
    }

    private static void RequireAggregateIdentity(ChatBotGatewayContext context, string? aggregateId, string message)
    {
        try
        {
            _ = new AggregateIdentity(context.TenantBinding.TenantId, ChatBotEventStore.DomainName, aggregateId!);
        }
        catch (ArgumentException invalid) when (string.Equals(invalid.ParamName, "aggregateId", StringComparison.Ordinal))
        {
            throw new CommandDispatchValidationException(message);
        }
    }

    /// <inheritdoc />
    public async ValueTask<string?> ValidateFreshCorrectionAsync(ChatBotGatewayContext context, AssociationDecisionInput input,
        CancellationToken cancellationToken)
    {
        try
        {
            // Validate against the same authoritative sources used at dispatch. Never bind a target,
            // modify the participating envelope or carry the first proof forward to the commit.
            _ = await BindDecisionAsync(context with { }, input, cancellationToken, preflight: true).ConfigureAwait(false);
            return null;
        }
        catch (AssociationCommitRefusedException refusal)
        {
            return refusal.Reason;
        }
        catch (CommandDispatchValidationException)
        {
            return ChatBotMessageCodes.CommandContractInvalid;
        }
    }

    private async ValueTask<(JsonElement Payload, DateTimeOffset CheckedAt, CorrectionImpactManifest? Manifest)> BindDecisionAsync(ChatBotGatewayContext context, AssociationDecisionInput input,
        CancellationToken token, bool preflight = false)
    {
        string tenant = context.TenantBinding.TenantId;
        string operation = input.Command.GetType().Name;
        string delivery = context.Submission.Request.CommandId;
        if (!input.Valid(clock.UtcNow) || input.Slot != AssociationDecisionSlot.ForRound(input.AssociationId, input.Revision!.Value) ||
            !GovernedOperationAggregate.TrySanitizeDecisionNote(input.Note, out _))
        {
            throw new CommandDispatchValidationException("Invalid association decision.");
        }

        ChatBotProfileAdmissionEvidence? verifiedProof = null;
        string reason = ChatBotMessageCodes.AssociationStaleEvidence;
        try
        {
            if (context.AdmissionEnvelope is not { } envelope)
            {
                throw new AssociationCommitRefusedException(ChatBotMessageCodes.AuditUnavailable);
            }
            if (authorizer is null || associationPolicy is null || associationSource is null || admissionEvidence is null)
            {
                throw new AssociationCommitRefusedException(ChatBotMessageCodes.DependencyDegraded);
            }
            if (context.Actor.Principal is not ChatBotAuthorityPrincipal principal || !principal.IsCurrent(clock.UtcNow) ||
                !preflight && context.PreparedAggregateId != input.AssociationId ||
                !AssociationDecisionInput.Permitted(operation, principal.Context.ActorClass,
                    ChatBotSurfaceOrigins.ToWireValue(context.Submission.Origin)) ||
                !principal.ReceiptScope.Any(scope => scope is { Owner: "ChatBot", Authority: "operation" } &&
                    scope.Operation == operation && scope.ResourceId == input.IntakeId))
            {
                throw new AssociationCommitRefusedException(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
            }

            var capture = await associationSource.ReadScoringCaptureAsync(tenant, input.IntakeId, token).ConfigureAwait(false);
            EffectiveAssociationPolicy? policy = await associationPolicy.ResolveAsync(tenant, token).ConfigureAwait(false);
            if (policy is null)
            {
                throw new AssociationCommitRefusedException(ChatBotMessageCodes.DependencyDegraded);
            }
            if (capture?.Context is not { Status: "current" } original)
            {
                throw new AssociationCommitRefusedException(reason);
            }

            string policyDigest = AssociationRoutingAudit.PolicyFingerprint(policy);
            GovernedOperationState? state = input.Initial && input.Revision == 0 ? null :
                await associationSource.ReadDecisionStateAsync(tenant, input.AssociationId, input.Revision!.Value, token).ConfigureAwait(false);
            if (input.Initial && input.Revision == 1 &&
                state is not { IsReprocessedReceived: true, AssociationLifecycleState: LifecycleState.Received })
            {
                throw new AssociationCommitRefusedException(reason);
            }
            AssociationDecisionSourceSnapshot? source = input.Initial
                ? new(input.AssociationId, input.IntakeId, tenant, original.MailboxId, original.ConversationId, original.ThreadId,
                    [], [], LifecycleState.Received, 0, AssociationThresholdBand.FailClosed, [AssociationReasonCode.NoAuthorizedCandidate],
                    policy.Thresholds.PolicyVersion, DeterministicAssociationScorer.CurrentKernelVersion, clock.UtcNow,
                    DeterministicAssociationScorer.MetadataOnlyRedactionState, DeterministicAssociationScorer.CollaborationRetentionClass,
                    original.SourceVersion, input.Schema, context.Submission.CorrelationId,
                    original.CaptureDigest, original.SourceVersion, policyDigest)
                : state?.AssociationDecisionSource;
            bool restoreThresholds = source is { Thresholds: null, Candidates.Count: > 0 } &&
                source.PolicyDigest == policyDigest && source.ThresholdPolicyVersion == policy.Thresholds.PolicyVersion;
            if (restoreThresholds) { source = source! with { Thresholds = policy.Thresholds }; }

            bool requiresCurrentPolicy = input.Command is not (AddWorkflowResolutionAnnotation or CorrectEmailProjectAssociation or ResumeEmailAssociationReview);
            bool policyChangedOnResume = input.Command is ResumeEmailAssociationReview && source is not null &&
                (source.PolicyDigest != policyDigest || source.ThresholdPolicyVersion != policy.Thresholds.PolicyVersion);
            if (source is null || source.CaptureDigest != original.CaptureDigest || source.CaptureVersion != original.SourceVersion ||
                source.SourceMailboxId != original.MailboxId || source.SourceConversationId != original.ConversationId ||
                source.SourceThreadId != original.ThreadId ||
                requiresCurrentPolicy && (source.PolicyDigest != policyDigest ||
                    source.ThresholdPolicyVersion != policy.Thresholds.PolicyVersion) ||
                state is not null && (state.DecisionHistory.ContainsKey(delivery) ||
                    state.Annotations.Any(note => note.DecisionAudit.EnvelopeId == delivery)) ||
                !GovernedOperationAggregate.MatchesDecision(input, state, source, tenant, context.Actor.ActorId, clock.UtcNow))
            {
                throw new AssociationCommitRefusedException(reason);
            }

            // Refresh only the selected candidate on confirmation. Corrections refresh both endpoints.
            AssociationCandidate[] candidates = [.. source.Candidates.Where(candidate =>
                input.Command switch
                {
                    AssociateEmailToProject confirm => candidate.ProjectId == confirm.ProjectId,
                    CorrectEmailProjectAssociation corr => candidate.ProjectId == corr.PriorProjectId || candidate.ProjectId == corr.TargetProjectId,
                    AddWorkflowResolutionAnnotation when state?.CurrentAssociationProjectId is { } current => candidate.ProjectId == current,
                    _ => true,
                })];
            string[] projects = input.Command is CorrectEmailProjectAssociation corrProjects
                ? [corrProjects.PriorProjectId, corrProjects.TargetProjectId]
                : input.Command is AddWorkflowResolutionAnnotation && state?.CurrentAssociationProjectId is { } corrected
                    ? [corrected]
                    : [.. candidates.Select(candidate => candidate.ProjectId)];
            reason = ChatBotAuthorizationReasonCodes.AuthorizationDenied;
            if (!await authorizer.RefreshAssociationAsync(principal, input.AssociationId, input.IntakeId, projects, token, operation).ConfigureAwait(false))
            {
                throw new AssociationCommitRefusedException(reason);
            }

            reason = ChatBotMessageCodes.AssociationStaleEvidence;
            AssociationRescoredSnapshot? rescoredSnapshot = null;
            if (input.Command is ResumeEmailAssociationReview || input.Command is not (AddWorkflowResolutionAnnotation or RejectEmailProjectAssociation or CorrectEmailProjectAssociation) && candidates.Length > 0)
            {
                AssociationDeterministicSignal[] signals = [.. candidates.SelectMany(candidate => candidate.ConfidenceInputs
                    .Where(static item => item.SignalClass != AssociationSignalClass.Correction)
                    .Select(item =>
                    new AssociationDeterministicSignal(item.SignalClass, candidate.ProjectId, item.EvidenceReference,
                        item.EvidenceFingerprint, item.Weight, policy.RequiredEvidence.Contains(item.SignalClass))))];
                bool signalsMatchCurrentPolicy = (candidates.Length == 0 || source.Thresholds == policy.Thresholds) &&
                    AssociationScoringOrchestrator.MatchesCurrentSignals(capture, policy, signals);
                if (input.Command is AssociateEmailToProject && !policy.RequiredEvidence.All(required =>
                        signals.Any(item => item.SignalClass == required)))
                {
                    throw new AssociationCommitRefusedException(reason);
                }

                if (!signalsMatchCurrentPolicy && input.Command is not ResumeEmailAssociationReview)
                {
                    throw new AssociationCommitRefusedException(reason);
                }

                AssociationDeterministicSignal[] querySignals = signalsMatchCurrentPolicy
                    ? signals
                    : [
                        .. AssociationScoringOrchestrator.DeriveCurrentRuleSignals(policy, capture),
                        .. signals
                            .Where(static item => item.SignalClass != AssociationSignalClass.MailboxRoutingRule)
                            .Select(item => AssociationScoringOrchestrator.VerifiedSignal(
                                original,
                                policy,
                                item.ProjectId,
                                item.SignalClass)),
                    ];

                var result = directory is null ? null : await directory.FindAuthorizedCandidatesAsync(new(tenant,
                    original.ConversationId, original.ThreadId, querySignals, context.Submission.CorrelationId, true), token).ConfigureAwait(false);
                if (result is not { IsAvailable: true })
                {
                    throw new AssociationCommitRefusedException(ChatBotMessageCodes.DependencyDegraded);
                }

                // Selecting the linked Project removes any disagreement with other nominations.
                // Keep owner-ambiguity detection even on zero-candidate resume while limiting the
                // legacy ConversationAmbiguous comparison to candidate-bearing sets.
                bool narrowedToThread = input.Command is AssociateEmailToProject && source.Candidates.Count > 1 &&
                    source.OwnerConversationAmbiguous is not null &&
                    signals.Any(signal => signal.SignalClass == AssociationSignalClass.ConversationThreadIdentifier);
                bool ownerAmbiguityChanged = source.OwnerConversationAmbiguous is { } ownerAmbiguous &&
                    ownerAmbiguous != result.OwnerConversationAmbiguous;
                bool legacyAmbiguityChanged = !narrowedToThread &&
                    result.ConversationAmbiguous != source.ReasonCodes.Contains(AssociationReasonCode.ConflictingDeterministicEvidence);
                AssociationCandidate[] deterministicCandidates = [.. candidates.Where(static candidate =>
                    candidate.ConfidenceInputs.Any(static item => item.SignalClass != AssociationSignalClass.Correction))];
                bool snapshotDrifted = policyChangedOnResume || !signalsMatchCurrentPolicy ||
                    result.Exclusions.Count != 0 || ownerAmbiguityChanged || deterministicCandidates.Length > 0 && legacyAmbiguityChanged ||
                    result.Candidates.Count != deterministicCandidates.Length || deterministicCandidates.Any(candidate =>
                        result.Candidates.SingleOrDefault(current => current.ProjectId == candidate.ProjectId) is not { } verified ||
                        verified.DisplayName != candidate.DisplayName ||
                        !AssociationScoringInput.OrderSignals(verified.Signals).SequenceEqual(
                            AssociationScoringInput.OrderSignals(querySignals.Where(item => item.ProjectId == candidate.ProjectId))));

                if (snapshotDrifted)
                {
                    // Story 2.8 F5 / Story 2.13 AC3: on ResumeEmailAssociationReview with candidate-bearing snapshot drift
                    // (rename, archival, exclusion, or policy update), rescore the immutable source against current authorized
                    // candidates before offering a fresh review round, preserving the prior defer decision and audit.
                    // Zero-candidate owner-ambiguity drift remains fail-closed.
                    if (input.Command is ResumeEmailAssociationReview && !(deterministicCandidates.Length == 0 && ownerAmbiguityChanged))
                    {
                        MailboxAuthenticityStrictnessPolicySnapshot? strictness = capture.Authenticity?.StrictnessPolicy is
                            { Strictness: MailboxAuthenticityStrictness.Strict or MailboxAuthenticityStrictness.Paranoid } verifiedStrictness
                            ? verifiedStrictness
                            : null;
                        AssociationScoringComputation recomputed = DeterministicAssociationScorer.Score(new AssociationScoringInput(
                            input.AssociationId,
                            input.IntakeId,
                            original.MailboxId,
                            original.ConversationId,
                            original.ThreadId,
                            querySignals,
                            result.Candidates,
                            result.Exclusions,
                            policy.Thresholds,
                            clock.UtcNow,
                            context.Submission.CorrelationId,
                            ExternalSender: capture.ExternalSender,
                            StrictnessPolicy: strictness,
                            Authenticity: capture.Authenticity,
                            DirectoryAvailable: true,
                            RequiredEvidence: policy.RequiredEvidence,
                            OwnerConversationAmbiguous: result.ConversationAmbiguous));

                        rescoredSnapshot = new AssociationRescoredSnapshot(
                            recomputed.Candidates,
                            recomputed.Exclusions,
                            recomputed.Result.ConfidenceScore,
                            recomputed.Result.ThresholdBand,
                            recomputed.Result.ReasonCodes,
                            policy.Thresholds.PolicyVersion,
                            policyDigest,
                            recomputed.Result.KernelVersion,
                            policy.Thresholds,
                            clock.UtcNow,
                            policy.RequiredEvidence);
                        projects = [.. rescoredSnapshot.Candidates.Select(static c => c.ProjectId)];
                    }
                    else
                    {
                        throw new AssociationCommitRefusedException(reason);
                    }
                }
            }

            // The immutable score need not include the new destination. A learned-only
            // candidate likewise has no deterministic signal that would refresh the owner.
            // On ResumeEmailAssociationReview, when a learned-only candidate was archived/excluded
            // while deferred, drop it via rescoring instead of deadlocking (Story 2.8 F5).
            string[] unverified = input.Command switch
            {
                CorrectEmailProjectAssociation correction => [correction.TargetProjectId],
                DeferEmailProjectAssociation =>
                    [.. candidates.Where(c => c.ConfidenceInputs.All(i => i.SignalClass == AssociationSignalClass.Correction))
                        .Select(c => c.ProjectId)],
                ResumeEmailAssociationReview when rescoredSnapshot is null =>
                    [.. candidates.Where(c => c.ConfidenceInputs.All(i => i.SignalClass == AssociationSignalClass.Correction))
                        .Select(c => c.ProjectId)],
                _ => [],
            };
            if (unverified.Length > 0)
            {
                var probes = unverified.Select(project => AssociationScoringOrchestrator.VerifiedSignal(
                    original, policy, project, AssociationSignalClass.ExplicitProjectIdentifier)).ToArray();
                var destinations = directory is null ? null : await directory.FindAuthorizedCandidatesAsync(new(tenant,
                    original.ConversationId, original.ThreadId, probes, context.Submission.CorrelationId), token).ConfigureAwait(false);
                if (destinations is not { IsAvailable: true })
                {
                    throw new AssociationCommitRefusedException(ChatBotMessageCodes.DependencyDegraded);
                }

                bool unverifiedDrifted = destinations.Exclusions.Count != 0 || destinations.Candidates.Count != probes.Length ||
                    probes.Any(probe => destinations.Candidates.Count(candidate => candidate.ProjectId == probe.ProjectId &&
                        candidate.Signals is [var signal] && signal == probe) != 1);
                if (unverifiedDrifted)
                {
                    if (input.Command is ResumeEmailAssociationReview)
                    {
                        HashSet<string> survivingLearned = destinations.Candidates
                            .Select(static candidate => candidate.ProjectId)
                            .ToHashSet(StringComparer.Ordinal);
                        AssociationCandidate[] surviving = [.. candidates.Where(c =>
                            c.ConfidenceInputs.Any(static i => i.SignalClass != AssociationSignalClass.Correction) ||
                            survivingLearned.Contains(c.ProjectId))];
                        rescoredSnapshot = new AssociationRescoredSnapshot(
                            surviving,
                            [.. source.Exclusions, .. destinations.Exclusions],
                            surviving.Length == 0 ? 0 : surviving.Max(static c => c.ConfidenceScore),
                            surviving.Length == 0 ? AssociationThresholdBand.FailClosed : source.ThresholdBand,
                            surviving.Length == 0 ? [AssociationReasonCode.NoAuthorizedCandidate] : source.ReasonCodes,
                            policy.Thresholds.PolicyVersion,
                            policyDigest,
                            source.DerivationKernelVersion,
                            policy.Thresholds,
                            clock.UtcNow,
                            policy.RequiredEvidence);
                        projects = [.. rescoredSnapshot.Candidates.Select(static c => c.ProjectId)];
                    }
                    else
                    {
                        throw new AssociationCommitRefusedException(reason);
                    }
                }
            }

            ChatBotProfileAdmissionEvidence? previousProof = context.AdmissionEvidence;
            string? opRefusal = await admissionEvidence.ValidateOperationAsync(context, token).ConfigureAwait(false);
            if (opRefusal is null or ChatBotMessageCodes.AssociationStaleEvidence &&
                context.AdmissionEvidence is { } fetchedProof &&
                (opRefusal is null || !ReferenceEquals(fetchedProof, previousProof) || fetchedProof.CurrentRevision != input.Revision))
            {
                verifiedProof = fetchedProof;
            }

            string? refusal = opRefusal ?? await admissionEvidence.ValidateProfileAsync(context, token).ConfigureAwait(false);
            if (refusal is not null || context.AdmissionEvidence is not { } proof)
            {
                throw new AssociationCommitRefusedException(refusal switch
                {
                    ChatBotMessageCodes.CommandContractInvalid or ChatBotAuthorizationReasonCodes.InvalidCommandPayload
                        => ChatBotMessageCodes.CommandContractInvalid,
                    ChatBotAuthorizationReasonCodes.AuthorizationDenied or ChatBotAuthorizationReasonCodes.CommandNotAllowlisted
                        or ChatBotAuthorizationReasonCodes.TenantMismatch or ChatBotAuthorizationReasonCodes.AuthenticationDenied
                        => ChatBotAuthorizationReasonCodes.AuthorizationDenied,
                    ChatBotMessageCodes.AssociationStaleEvidence => ChatBotMessageCodes.AssociationStaleEvidence,
                    ChatBotMessageCodes.AuditUnavailable => ChatBotMessageCodes.AuditUnavailable,
                    _ => ChatBotMessageCodes.DependencyDegraded,
                });
            }
            verifiedProof = proof;
            if (proof.CurrentRevision != input.Revision ||
                proof.TenantId != tenant || proof.ActorId != context.Actor.ActorId || proof.OperationId != delivery ||
                proof.CommandType != operation || proof.Profile != context.AdmissionProfile || proof.ObservedAt > clock.UtcNow ||
                proof.ExpiresAt <= clock.UtcNow || proof.AuthorizedDecisionSlotId != input.Slot ||
                input.Slot != AssociationDecisionSlot.ForRound(input.AssociationId, proof.CurrentRevision) ||
                input.Command is DeferEmailProjectAssociation defer &&
                    proof.StageReferences.GetValueOrDefault("defer-owner") != AssociationRoutingAudit.Digest(new
                    {
                        TenantId = tenant, defer.AssociationId, defer.IntakeId, defer.OwnerId,
                    }) ||
                input.Command is SkipEmailAssociation skip && proof.StageReferences.GetValueOrDefault($"skip-{skip.Reason}") !=
                    AssociationRoutingAudit.Digest(new { TenantId = tenant, skip.AssociationId, skip.IntakeId, skip.Reason, skip.EvidenceReference, original.CaptureDigest }))
            {
                throw new AssociationCommitRefusedException(reason);
            }

            var refreshed = await associationPolicy.ResolveAsync(tenant, token).ConfigureAwait(false)
                ?? throw new AssociationCommitRefusedException(ChatBotMessageCodes.DependencyDegraded);
            if (AssociationRoutingAudit.PolicyFingerprint(refreshed) != policyDigest)
            {
                throw new AssociationCommitRefusedException(reason);
            }

            reason = ChatBotAuthorizationReasonCodes.AuthorizationDenied;
            if (!await authorizer.RefreshAssociationAsync(principal, input.AssociationId, input.IntakeId, projects, token, operation).ConfigureAwait(false) ||
                principal.ScoringReceiptScope is not { Count: > 0 } scope)
            {
                throw new AssociationCommitRefusedException(reason);
            }

            CorrectionImpactManifest? manifest = null;
            if (input.Command is CorrectEmailProjectAssociation change)
            {
                // Both preflight and final participation resolve the trusted inventory independently.
                // Neither the public request nor the workflow can supply, select or trim membership.
                DateTimeOffset started = clock.UtcNow;
                if (correctionInventory is null ||
                    await correctionInventory.ReadAsync(tenant, change, delivery, context.Submission.CorrelationId, started, token)
                        .ConfigureAwait(false) is not { } inventory)
                {
                    throw new AssociationCommitRefusedException(ChatBotMessageCodes.DependencyDegraded);
                }

                manifest = inventory.Snapshot();
                if (manifest.TenantId != tenant || manifest.OperationId != delivery || manifest.StartedAtUtc != started ||
                    started < source.DetectedAt ||
                    manifest.CorrelationId != context.Submission.CorrelationId || manifest.AssociationId != input.AssociationId ||
                    manifest.IntakeId != input.IntakeId || manifest.PriorProjectId != change.PriorProjectId ||
                    manifest.CorrectedProjectId != change.TargetProjectId || manifest.SourceVersion != input.Version + 1 ||
                    correctionCatalog?.SloScope == CorrectionPropagationScope.M2 && !manifest.IncludesVector || !manifest.IsValid())
                {
                    throw new AssociationCommitRefusedException(ChatBotMessageCodes.DependencyDegraded);
                }
            }

            var correctionPolicy = input.Command is CorrectEmailProjectAssociation ? policy : null;
            string before = (state?.AssociationLifecycleState ?? LifecycleState.Received).ToString();
            string after = input.Target?.ToString() ?? before;
            var participating = envelope with
            {
                ResourceId = input.AssociationId,
                PolicySnapshotId = correctionPolicy?.Thresholds.PolicyVersion ?? source.ThresholdPolicyVersion,
                StateTransition = $"{before}->{after}",
                ReasonCode = input.Reason,
                Outcome = after,
                SourceEvidenceRefs = [
                    .. envelope.SourceEvidenceRefs, .. principal.ScoringAuthorityReferences,
                    $"decision-envelope:{delivery}", $"decision-slot:{input.Slot}", $"revision:{input.Revision}",
                    $"capture:{source.CaptureDigest}", $"policy:{(correctionPolicy is null ? source.PolicyDigest : policyDigest)}", $"kernel:{source.DerivationKernelVersion}",
                    $"decision:{AssociationRoutingAudit.Digest((object)input.Command)}",
                    .. manifest is null ? Array.Empty<string>() : [$"correction-inventory:{manifest.InventoryDigest}"],
                    .. rescoredSnapshot is null ? Array.Empty<string>() : ["rescored-on-resume:true", $"rescored-policy:{rescoredSnapshot.PolicyDigest}", $"rescored-kernel:{rescoredSnapshot.DerivationKernelVersion}"],
                ],
            };
            context.SetAdmissionEnvelope(participating);
            reason = ChatBotMessageCodes.AuditUnavailable;
            if (await admissionEvidence.ValidateAtomicParticipationAsync(context, token).ConfigureAwait(false) is null)
            {
                token.ThrowIfCancellationRequested();
                reason = ChatBotMessageCodes.AssociationStaleEvidence;
                DateTimeOffset now = clock.UtcNow;
                if (!principal.IsCurrent(now))
                {
                    throw new AssociationCommitRefusedException(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
                }
                if (proof.ObservedAt <= now && now < proof.ExpiresAt && source.DetectedAt <= now && input.Valid(now) &&
                    (manifest is null || manifest.StartedAtUtc <= now && now < manifest.EstimatedCompletionAtUtc))
                {
                    return (AssociationDecisionAudit.Create(input, source, delivery, context.Actor.ActorId, principal.Context.ActorClass,
                        ChatBotSurfaceOrigins.ToWireValue(context.Submission.Origin), context.Submission.CorrelationId,
                        AssociationRoutingAudit.Digest(participating),
                        AssociationRoutingAudit.Digest(scope), now, proof.ExpiresAt, correctionPolicy)
                        .Bind(input, source, restoreThresholds ? policy : null, correctionPolicy, manifest, rescoredSnapshot), now, manifest);
                }
            }
        }
        catch (AssociationCommitRefusedException refusal)
        {
            reason = refusal.Reason;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            reason = ChatBotMessageCodes.DependencyDegraded;
        }

        token.ThrowIfCancellationRequested();
        if (reason == ChatBotMessageCodes.CommandContractInvalid)
        {
            throw new CommandDispatchValidationException("Invalid association decision.");
        }
        if (preflight || reason is ChatBotMessageCodes.AuditUnavailable or ChatBotMessageCodes.DependencyDegraded)
        {
            throw new AssociationCommitRefusedException(reason);
        }

        DateTimeOffset refusedAt = clock.UtcNow;
        var observed = context.Actor.Principal is ChatBotAuthorityPrincipal current && current.IsCurrent(refusedAt)
            ? verifiedProof : null;
        if (attempts is null || !await attempts.RecordAsync(reason == ChatBotMessageCodes.AssociationStaleEvidence
                ? ChatBotAttemptKind.InvalidTransition : ChatBotAttemptKind.AuthorizationDenial,
            context.Actor.RequestContext, operation, reason, context.Submission.CorrelationId, token, context.PreparedAggregateId, null,
            AssociationRoutingAudit.AttemptEvidence(context, input.Revision.Value, observed, refusedAt),
            ChatBotOperationId.TryParse(delivery, out var id) ? id : null,
            AssociationRoutingAudit.VerifiedDecisionSlot(context, input, observed, refusedAt)).ConfigureAwait(false))
        {
            reason = ChatBotMessageCodes.AuditUnavailable;
        }

        throw new AssociationCommitRefusedException(reason);
    }

    private async ValueTask RequireCorrectedContextReadyAsync(string tenantId, string? projectId, CancellationToken cancellationToken,
        string reason = ChatBotRefusalReasonCodes.CorrectedContextInvalidated)
    {
        if (string.IsNullOrWhiteSpace(projectId))
        {
            throw new CommandDispatchValidationException("A current Project is required.");
        }

        if (correctedContextReadiness is null)
        {
            return;
        }

        CorrectedContextReadiness readiness = await correctedContextReadiness
            .EvaluateProjectAsync(tenantId, projectId, cancellationToken)
            .ConfigureAwait(false);
        if (!readiness.IsUsable)
        {
            throw new AssociationCommitRefusedException(reason);
        }
    }

    private Dictionary<string, string> BuildExtensions(ChatBotGatewayContext context, EventStoreDispatchPlan plan)
    {
        Dictionary<string, string> extensions = new(StringComparer.Ordinal)
        {
            ["surfaceOrigin"] = ChatBotSurfaceOrigins.ToWireValue(context.Submission.Origin),
            ["actorId"] = context.Actor.ActorId,
            ["decidedAt"] = (plan.DecisionTime ?? clock.UtcNow).ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        };

        extensions["actorType"] = context.Actor.RequestContext?.ActorClass ?? context.Actor.ActorType;
        if (context.Actor.RequestContext?.ServiceClientId is { } clientId)
        {
            extensions["serviceClientId"] = clientId;
        }

        if (!string.IsNullOrWhiteSpace(context.Submission.TaskId))
        {
            extensions["taskId"] = context.Submission.TaskId;
        }

        if (admissionMarker is not null)
        {
            extensions[DataProtectionChatBotAdmissionMarker.ExtensionKey] = admissionMarker.Create(
                context.Submission.Request.CommandId,
                context.TenantBinding.TenantId,
                plan.AggregateId,
                plan.CommandType,
                plan.Payload,
                context.Submission.CorrelationId,
                context.Actor.ActorId,
                ChatBotSurfaceOrigins.ToWireValue(context.Submission.Origin),
                context.Submission.TaskId);
        }

        return extensions;
    }

    private async ValueTask<(JsonElement Payload, DateTimeOffset CheckedAt)> BindReprocessAsync(
        ChatBotGatewayContext context,
        ReprocessEmailAssociation command,
        CancellationToken token)
    {
        string tenant = context.TenantBinding.TenantId;
        string delivery = context.Submission.Request.CommandId;
        string reason = ChatBotMessageCodes.AssociationStaleEvidence;
        try
        {
            if (context.AdmissionEnvelope is not { } envelope)
            {
                throw new AssociationCommitRefusedException(ChatBotMessageCodes.AuditUnavailable);
            }

            if (authorizer is null || associationPolicy is null || associationSource is null || admissionEvidence is null)
            {
                throw new AssociationCommitRefusedException(ChatBotMessageCodes.DependencyDegraded);
            }

            if (context.Actor.Principal is not ChatBotAuthorityPrincipal principal ||
                !principal.IsCurrent(clock.UtcNow) ||
                context.PreparedAggregateId != command.SuccessorAssociationId ||
                principal.Context.ActorClass != "human" ||
                ChatBotSurfaceOrigins.ToWireValue(context.Submission.Origin) != "ui" ||
                !principal.ReceiptScope.Any(scope => scope is { Owner: "ChatBot", Authority: "operation" } &&
                    scope.Operation == nameof(ReprocessEmailAssociation) && scope.ResourceId == command.IntakeId) ||
                !principal.ReceiptScope.Any(scope => scope is { Owner: "ChatBot", Authority: "operation" } &&
                    scope.Operation == nameof(ReprocessEmailAssociation) && scope.ResourceId == command.PredecessorAssociationId))
            {
                throw new AssociationCommitRefusedException(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
            }

            var capture = await associationSource.ReadScoringCaptureAsync(tenant, command.IntakeId, token).ConfigureAwait(false);
            EffectiveAssociationPolicy? policy = await associationPolicy.ResolveAsync(tenant, token).ConfigureAwait(false);
            if (policy is null)
            {
                throw new AssociationCommitRefusedException(ChatBotMessageCodes.DependencyDegraded);
            }

            if (capture?.Context is not { Status: "current" } original)
            {
                throw new AssociationCommitRefusedException(ChatBotMessageCodes.AssociationStaleEvidence);
            }

            GovernedOperationState? predecessorState = await associationSource
                .ReadDecisionStateAsync(tenant, command.PredecessorAssociationId, command.ExpectedRevision, token)
                .ConfigureAwait(false);
            if (predecessorState is null ||
                predecessorState.AssociationLifecycleState is not (LifecycleState.Rejected or LifecycleState.Failed or LifecycleState.Skipped) ||
                predecessorState.LastDecision is not { } predecessorDecision ||
                !string.Equals(predecessorDecision.EnvelopeId, command.PredecessorDecisionEnvelopeId, StringComparison.Ordinal) ||
                !string.Equals(predecessorDecision.DecisionSlotId, command.DecisionSlotId, StringComparison.Ordinal) ||
                predecessorState.AssociationDecisionSource is not { } predecessorSource ||
                !string.Equals(predecessorSource.CaptureDigest, original.CaptureDigest, StringComparison.Ordinal) ||
                !string.Equals(command.CandidateEvidenceFingerprint, original.CaptureDigest, StringComparison.Ordinal))
            {
                throw new AssociationCommitRefusedException(ChatBotMessageCodes.AssociationStaleEvidence);
            }

            // Story 2.13 Note 1: terminal Skipped workflows bind strictly to their reserved SuccessorAssociationId.
            LifecycleState predecessorLifecycle = predecessorState.AssociationLifecycleState.Value;
            string? reservedSkipSuccessor = predecessorDecision.SuccessorAssociationId ?? predecessorState.AssociationSuccessorId;
            if (predecessorLifecycle == LifecycleState.Skipped &&
                (string.IsNullOrWhiteSpace(reservedSkipSuccessor) ||
                 !string.Equals(reservedSkipSuccessor, command.SuccessorAssociationId, StringComparison.Ordinal)))
            {
                throw new AssociationCommitRefusedException(ChatBotMessageCodes.AssociationStaleEvidence);
            }

            reason = ChatBotAuthorizationReasonCodes.AuthorizationDenied;
            if (!await authorizer.RefreshAssociationAsync(principal, command.PredecessorAssociationId, command.IntakeId, [], token, nameof(ReprocessEmailAssociation)).ConfigureAwait(false))
            {
                throw new AssociationCommitRefusedException(reason);
            }

            reason = ChatBotMessageCodes.AssociationStaleEvidence;
            string? opRefusal = await admissionEvidence.ValidateOperationAsync(context, token).ConfigureAwait(false);
            string? profileRefusal = opRefusal ?? await admissionEvidence.ValidateProfileAsync(context, token).ConfigureAwait(false);
            if (profileRefusal is not null || context.AdmissionEvidence is not { } proof)
            {
                throw new AssociationCommitRefusedException(profileRefusal switch
                {
                    ChatBotMessageCodes.CommandContractInvalid or ChatBotAuthorizationReasonCodes.InvalidCommandPayload
                        => ChatBotMessageCodes.CommandContractInvalid,
                    ChatBotAuthorizationReasonCodes.AuthorizationDenied or ChatBotAuthorizationReasonCodes.CommandNotAllowlisted
                        or ChatBotAuthorizationReasonCodes.TenantMismatch or ChatBotAuthorizationReasonCodes.AuthenticationDenied
                        => ChatBotAuthorizationReasonCodes.AuthorizationDenied,
                    ChatBotMessageCodes.AssociationStaleEvidence => ChatBotMessageCodes.AssociationStaleEvidence,
                    ChatBotMessageCodes.AuditUnavailable => ChatBotMessageCodes.AuditUnavailable,
                    _ => ChatBotMessageCodes.DependencyDegraded,
                });
            }

            if (proof.TenantId != tenant || proof.ActorId != context.Actor.ActorId ||
                proof.OperationId != delivery || proof.CommandType != nameof(ReprocessEmailAssociation) ||
                proof.Profile != context.AdmissionProfile || proof.ObservedAt > clock.UtcNow ||
                proof.ExpiresAt <= clock.UtcNow)
            {
                throw new AssociationCommitRefusedException(ChatBotMessageCodes.AssociationStaleEvidence);
            }

            string policyDigest = AssociationRoutingAudit.PolicyFingerprint(policy);
            AssociationDecisionSourceSnapshot captureSnapshot = new(
                command.SuccessorAssociationId,
                command.IntakeId,
                tenant,
                original.MailboxId,
                original.ConversationId,
                original.ThreadId,
                [],
                [],
                LifecycleState.Received,
                0,
                AssociationThresholdBand.FailClosed,
                [AssociationReasonCode.NoAuthorizedCandidate],
                policy.Thresholds.PolicyVersion,
                DeterministicAssociationScorer.CurrentKernelVersion,
                clock.UtcNow,
                DeterministicAssociationScorer.MetadataOnlyRedactionState,
                DeterministicAssociationScorer.CollaborationRetentionClass,
                original.SourceVersion,
                command.SchemaVersion,
                context.Submission.CorrelationId,
                original.CaptureDigest,
                original.SourceVersion,
                policyDigest);

            reason = ChatBotAuthorizationReasonCodes.AuthorizationDenied;
            if (!await authorizer.RefreshAssociationAsync(principal, command.SuccessorAssociationId, command.IntakeId, [], token, nameof(ReprocessEmailAssociation)).ConfigureAwait(false) ||
                principal.ScoringReceiptScope is not { Count: > 0 } scope)
            {
                throw new AssociationCommitRefusedException(reason);
            }

            var participating = envelope with
            {
                ResourceId = command.SuccessorAssociationId,
                PolicySnapshotId = policy.Thresholds.PolicyVersion,
                StateTransition = $"{predecessorLifecycle}->Received",
                ReasonCode = ChatBotMessageCodes.ReprocessCreated,
                Outcome = LifecycleState.Received.ToString(),
                SourceEvidenceRefs =
                [
                    .. envelope.SourceEvidenceRefs,
                    .. principal.ScoringAuthorityReferences,
                    $"decision-envelope:{delivery}",
                    $"predecessor-association:{command.PredecessorAssociationId}",
                    $"successor-association:{command.SuccessorAssociationId}",
                    $"supersedes:{command.PredecessorAssociationId}",
                    $"superseded_by:{command.SuccessorAssociationId}",
                    $"predecessor-decision-envelope:{command.PredecessorDecisionEnvelopeId}",
                    $"predecessor-slot:{command.DecisionSlotId}",
                    $"predecessor-state:{predecessorLifecycle}",
                    $"predecessor-revision:{command.ExpectedRevision}",
                    $"capture:{original.CaptureDigest}",
                    $"policy:{policyDigest}",
                    $"kernel:{DeterministicAssociationScorer.CurrentKernelVersion}",
                ],
            };
            context.SetAdmissionEnvelope(participating);
            reason = ChatBotMessageCodes.AuditUnavailable;
            if (await admissionEvidence.ValidateAtomicParticipationAsync(context, token).ConfigureAwait(false) is null)
            {
                token.ThrowIfCancellationRequested();
                DateTimeOffset now = clock.UtcNow;
                if (!principal.IsCurrent(now))
                {
                    throw new AssociationCommitRefusedException(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
                }

                if (proof.ObservedAt <= now && now < proof.ExpiresAt)
                {
                    AssociationReprocessProof reprocessProof = AssociationReprocessProof.Create(
                        command,
                        predecessorLifecycle,
                        command.ExpectedRevision,
                        reservedSkipSuccessor,
                        captureSnapshot,
                        delivery,
                        context.Actor.ActorId,
                        principal.Context.ActorClass,
                        ChatBotSurfaceOrigins.ToWireValue(context.Submission.Origin),
                        context.Submission.CorrelationId,
                        AssociationRoutingAudit.Digest(participating),
                        AssociationRoutingAudit.Digest(scope),
                        now,
                        proof.ExpiresAt);
                    return (reprocessProof.Bind(command), now);
                }

                reason = ChatBotMessageCodes.AssociationStaleEvidence;
            }
        }
        catch (AssociationCommitRefusedException refusal)
        {
            reason = refusal.Reason;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            reason = ChatBotMessageCodes.DependencyDegraded;
        }

        token.ThrowIfCancellationRequested();
        if (reason == ChatBotMessageCodes.CommandContractInvalid)
        {
            throw new CommandDispatchValidationException("Invalid association reprocess command.");
        }

        if (reason is ChatBotMessageCodes.AuditUnavailable or ChatBotMessageCodes.DependencyDegraded)
        {
            throw new AssociationCommitRefusedException(reason);
        }

        if (attempts is null || !await attempts.RecordAsync(
            reason == ChatBotMessageCodes.AssociationStaleEvidence
                ? ChatBotAttemptKind.InvalidTransition
                : ChatBotAttemptKind.AuthorizationDenial,
            context.Actor.RequestContext,
            nameof(ReprocessEmailAssociation),
            reason,
            context.Submission.CorrelationId,
            token,
            command.SuccessorAssociationId,
            null,
            [
                $"predecessor-association:{command.PredecessorAssociationId}",
                $"successor-association:{command.SuccessorAssociationId}",
                $"predecessor-revision:{command.ExpectedRevision}",
            ]).ConfigureAwait(false))
        {
            reason = ChatBotMessageCodes.AuditUnavailable;
        }

        throw new AssociationCommitRefusedException(reason);
    }

    private sealed record EventStoreDispatchPlan(
        string AggregateId,
        string CommandType,
        JsonElement Payload,
        CorrectionPropagationRequest? CorrectionPropagation = null,
        IngestionBindingRequest? IngestionBinding = null,
        ScoreMailboxMessageAssociation? Score = null,
        AssociationDecisionInput? Decision = null,
        DateTimeOffset? DecisionTime = null,
        string? ReadinessProject = null,
        ReprocessEmailAssociation? Reprocess = null);
}
