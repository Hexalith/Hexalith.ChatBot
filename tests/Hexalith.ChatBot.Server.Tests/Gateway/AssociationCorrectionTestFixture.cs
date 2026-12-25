using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Streams;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>
/// Builds verified authoritative capture and association streams plus policy/authority fixtures so
/// association correction tests exercise the real Story 2.10 fail-closed proof path.
/// </summary>
internal sealed class AssociationCorrectionTestFixture
{
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string ConfirmMessageId = "01ARZ3NDEKTSV4RRFFQ69G5FB3";

    public AssociationCorrectionTestFixture(
        ISystemClock clock,
        string tenantId,
        string associationId,
        string intakeId,
        string priorProjectId,
        string targetProjectId,
        string targetEvidenceFingerprint,
        long currentSourceVersion = 2,
        ChatBotRequestAuthorizer? authorizer = null,
        IChatBotAdmissionEvidenceValidator? admissionEvidence = null,
        bool learnedOnlyNeedsReview = false)
    {
        ArgumentNullException.ThrowIfNull(clock);
        DateTimeOffset now = clock.UtcNow;
        EffectiveAssociationPolicy policy = EffectiveAssociationPolicy.DefaultM0;
        string policyDigest = AssociationRoutingAudit.PolicyFingerprint(policy);

        MailboxMessageIntakeCaptured capture = new(
            intakeId,
            "provider",
            "source@example.invalid",
            "conversation-001",
            "thread-001",
            "controlled-mailbox-001",
            new("sender@example.invalid", null),
            [],
            now,
            null,
            null,
            [],
            "UTC",
            "intake",
            "mail-provenance",
            "source-derivation",
            "metadata-only",
            "source-email",
            1,
            IntakeOutcomeState: MailboxIntakeOutcomeState.Captured);
        ProjectionEventDto captureDto = new(
            typeof(MailboxMessageIntakeCaptured).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(capture, JsonSerializerOptions.Web),
            "json",
            1,
            now,
            CorrelationId,
            "01ARZ3NDEKTSV4RRFFQ69G5FB1");
        MailboxAssociationContextView captureView = MailboxAssociationContextFold.Normalize(tenantId, intakeId, captureDto);

        AssociationEvidenceReference priorRef = new(
            "ref:prior",
            "hash-project",
            "mailbox-metadata",
            nameof(AssociationSignalClass.ExplicitProjectIdentifier),
            "project-prior",
            "available",
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            "fresh")
        {
            RetentionClass = DeterministicAssociationScorer.CollaborationRetentionClass,
        };
        AssociationEvidenceReference targetRef = new(
            "ref:target",
            targetEvidenceFingerprint,
            "mailbox-metadata",
            nameof(AssociationSignalClass.ExplicitProjectIdentifier),
            "project-target",
            "available",
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            "fresh")
        {
            RetentionClass = DeterministicAssociationScorer.CollaborationRetentionClass,
        };
        AssociationCandidate[] candidates = learnedOnlyNeedsReview
            ? [
                new(
                    targetProjectId,
                    null,
                    0.20,
                    1,
                    [AssociationReasonCode.CorrectionLearnedSignalApplied],
                    [
                        new AssociationEvidenceReference(
                            $"correction-learned:{associationId}:correction:3",
                            targetEvidenceFingerprint,
                            "correction",
                            "correction",
                            "conversation-thread-correction",
                            "available",
                            DeterministicAssociationScorer.MetadataOnlyRedactionState,
                            "fresh",
                            0.20)
                        {
                            RetentionClass = DeterministicAssociationScorer.CollaborationRetentionClass,
                        },
                    ],
                    [
                        new AssociationConfidenceInput(
                            AssociationSignalClass.Correction,
                            AssociationReasonCode.CorrectionLearnedSignalApplied,
                            0.20,
                            $"correction-learned:{associationId}:correction:3",
                            targetEvidenceFingerprint),
                    ],
                    false),
            ]
            : [
                new(
                    priorProjectId,
                    "Prior Project",
                    0.78,
                    1,
                    [AssociationReasonCode.ExplicitProjectIdentifierMatched],
                    [priorRef],
                    [new AssociationConfidenceInput(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, 0.78, "ref:prior", "hash-project")],
                    true),
                new(
                    targetProjectId,
                    "Target Project",
                    0.76,
                    2,
                    [AssociationReasonCode.ExplicitProjectIdentifierMatched],
                    [targetRef],
                    [new AssociationConfidenceInput(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, 0.76, "ref:target", targetEvidenceFingerprint)],
                    true),
            ];

        string dummyDigest = new('a', 64);
        MailboxAssociationCandidatesGenerated generated = new(
            associationId,
            intakeId,
            tenantId,
            captureView.MailboxId,
            captureView.ConversationId,
            captureView.ThreadId,
            candidates,
            [],
            LifecycleState.NeedsReview,
            learnedOnlyNeedsReview ? 0.20 : 0.78,
            learnedOnlyNeedsReview ? AssociationThresholdBand.FailClosed : AssociationThresholdBand.Ambiguous,
            AssociationScoringOutcome.CandidatesGenerated,
            learnedOnlyNeedsReview ? [AssociationReasonCode.CorrectionLearnedSignalApplied] : [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            policy.Thresholds.PolicyVersion,
            learnedOnlyNeedsReview ? CorrectionLearnedSignalScorer.CurrentM1KernelVersion : DeterministicAssociationScorer.CurrentKernelVersion,
            now,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            DeterministicAssociationScorer.CollaborationRetentionClass,
            1,
            "chatbot.association-decision-command.v1",
            CorrelationId,
            RoutingAudit: new AssociationRoutingAudit(
                "01ARZ3NDEKTSV4RRFFQ69G5FB2",
                "01ARZ3NDEKTSV4RRFFQ69G5FB2",
                tenantId,
                "actor-alpha",
                "service",
                "worker",
                CorrelationId,
                0,
                captureView.SourceVersion,
                captureView.CaptureDigest,
                policyDigest,
                policy.RequiredEvidence,
                dummyDigest,
                "scored",
                false),
            Thresholds: policy.Thresholds);

        AssociationDecisionAudit confirmAudit = new(
            ConfirmMessageId,
            "actor-alpha",
            "human",
            "ui",
            CorrelationId,
            dummyDigest,
            AssociationDecisionSlot.ForRound(associationId, 1),
            1,
            dummyDigest,
            dummyDigest,
            dummyDigest,
            captureView.CaptureDigest,
            captureView.SourceVersion,
            policyDigest,
            now,
            now.AddMinutes(5),
            "AssociateEmailToProject",
            "view-project",
            null,
            null,
            null,
            null);

        MailboxEmailAssociationConfirmed confirmed = new(
            associationId,
            intakeId,
            tenantId,
            "actor-alpha",
            "human",
            captureView.MailboxId,
            captureView.ConversationId,
            captureView.ThreadId,
            AssociationDecisionKind.Associate,
            priorProjectId,
            "Prior Project",
            [priorProjectId],
            [priorRef],
            candidates[0].ConfidenceInputs,
            0.78,
            AssociationThresholdBand.Ambiguous,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            policy.Thresholds.PolicyVersion,
            DeterministicAssociationScorer.CurrentKernelVersion,
            now,
            now,
            AssociationCandidateView.MailboxSourceProvenance,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            DeterministicAssociationScorer.CollaborationRetentionClass,
            2,
            "chatbot.association-decision-command.v1",
            CorrelationId,
            "ui",
            null,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            policy.Thresholds.PolicyVersion,
            confirmAudit,
            [candidates[0]]);

        List<StreamReadEvent> associationEvents = learnedOnlyNeedsReview
            ? [ToStreamEvent(1, generated, now, "01ARZ3NDEKTSV4RRFFQ69G5FB2")]
            : [
                ToStreamEvent(1, generated, now, "01ARZ3NDEKTSV4RRFFQ69G5FB2"),
                ToStreamEvent(2, confirmed, now, ConfirmMessageId),
            ];

        for (long sequence = 3; sequence <= currentSourceVersion; sequence++)
        {
            string messageId = AssociationDecisionSlot.ForRound(associationId, sequence + 100);
            AssociationDecisionAudit noteAudit = confirmAudit with
            {
                EnvelopeId = messageId,
                DecisionSlotId = AssociationDecisionSlot.ForRound(associationId, sequence - 1),
                ExpectedRevision = sequence - 1,
                Reason = nameof(AddWorkflowResolutionAnnotation),
                NextAction = "view-history",
                NoteReference = $"note-{sequence}",
            };
            MailboxAssociationAnnotated annotated = new(
                associationId,
                intakeId,
                tenantId,
                ConfirmMessageId,
                $"note-{sequence}",
                null,
                "actor-alpha",
                now,
                CorrelationId,
                DeterministicAssociationScorer.CollaborationRetentionClass,
                DeterministicAssociationScorer.MetadataOnlyRedactionState,
                sequence,
                noteAudit);
            associationEvents.Add(ToStreamEvent(sequence, annotated, now, messageId));
        }

        StreamReader = new StaticAuthoritativeStreamReader(
            tenantId,
            intakeId,
            [ToStreamEvent(1, capture, now, "01ARZ3NDEKTSV4RRFFQ69G5FB1")],
            associationId,
            associationEvents);
        AssociationSource = new MailboxAssociationSourceReader(StreamReader);
        AssociationPolicy = new AssociationPolicyResolver(new DefaultM0PolicySource(), clock);
        Authorizer = authorizer ?? RegressionAuthorityFixture.Authorizer(clock);
        AdmissionEvidence = admissionEvidence ?? new StaticCorrectionAdmissionEvidenceValidator(
            clock,
            associationId,
            currentSourceVersion);
    }

    public IAuthoritativeEventStreamReader StreamReader { get; }

    public MailboxAssociationSourceReader AssociationSource { get; }

    public AssociationPolicyResolver AssociationPolicy { get; }

    public ChatBotRequestAuthorizer Authorizer { get; }

    public IChatBotAdmissionEvidenceValidator AdmissionEvidence { get; }

    internal ChatBotGatewayContext? Admitted => (AdmissionEvidence as StaticCorrectionAdmissionEvidenceValidator)?.Admitted;

    public static AuditEnvelope PreCommitEnvelope(ChatBotGatewayContext context, DateTimeOffset timestamp)
        => AuditEnvelopeFactory.PreCommit(
            context,
            new LifecycleTransitionDefinition(LifecycleStates.Associated, LifecycleStates.Correcting),
            timestamp);

    private static StreamReadEvent ToStreamEvent<T>(long sequence, T payload, DateTimeOffset timestamp, string messageId)
        => new(
            sequence,
            typeof(T).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(payload, JsonSerializerOptions.Web),
            "json",
            1,
            messageId,
            CorrelationId,
            null,
            timestamp,
            null);

    private sealed class StaticCorrectionAdmissionEvidenceValidator(
        ISystemClock clock,
        string associationId,
        long currentSourceVersion) : IChatBotAdmissionEvidenceValidator
    {
        internal ChatBotGatewayContext? Admitted { get; private set; }

        public ValueTask<string?> ValidateOperationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            Admitted = context;
            return ValueTask.FromResult<string?>(null);
        }

        public ValueTask<string?> ValidateClassificationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult<string?>(null);

        public ValueTask<string?> ValidateProfileAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            ChatBotAdmissionProfile profile = context.AdmissionProfile ?? ChatBotAdmissionProfile.Workflow;
            if (context.AdmissionProfile is null)
            {
                context.SelectAdmissionProfile(profile);
            }

            DateTimeOffset now = clock.UtcNow;
            context.SetAdmissionEvidence(new ChatBotProfileAdmissionEvidence(
                context.TenantBinding.TenantId,
                context.Actor.ActorId,
                context.Submission.Request.CommandType,
                context.Submission.Request.CommandId,
                profile,
                currentSourceVersion,
                $"concurrency:{associationId}:{currentSourceVersion}",
                new Dictionary<string, string>(StringComparer.Ordinal),
                now,
                now.AddMinutes(5),
                AuthorizedDecisionSlotId: AssociationDecisionSlot.ForRound(associationId, currentSourceVersion)));
            return ValueTask.FromResult<string?>(null);
        }

        public ValueTask<string?> ValidateAtomicParticipationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult<string?>(context.Submission.Request.Concurrency is null ? null : Hexalith.ChatBot.Contracts.Messages.ChatBotMessageCodes.CanonicalExecutionUnavailable);
    }

    private sealed class DefaultM0PolicySource : IAssociationPolicySource
    {
        public ValueTask<AssociationPolicyResolution> ReadAsync(string tenantId, CancellationToken token)
            => ValueTask.FromResult(AssociationPolicyResolution.Missing);
    }

    private sealed class StaticAuthoritativeStreamReader(
        string tenantId,
        string intakeId,
        IReadOnlyList<StreamReadEvent> intakeEvents,
        string associationId,
        IReadOnlyList<StreamReadEvent> associationEvents) : IAuthoritativeEventStreamReader
    {
        public Task<AuthoritativeStreamReadResult> ReadAsync(AggregateIdentity identity, CancellationToken cancellationToken = default)
        {
            if (identity.TenantId != tenantId || identity.Domain != MailboxAssociationProjectionBinding.Domain)
            {
                return Task.FromResult(new AuthoritativeStreamReadResult(null, "source-unverified"));
            }

            IReadOnlyList<StreamReadEvent>? events = identity.AggregateId == intakeId
                ? intakeEvents
                : identity.AggregateId == associationId
                    ? associationEvents
                    : null;
            return Task.FromResult(events is null
                ? new AuthoritativeStreamReadResult(null, "source-unverified")
                : new AuthoritativeStreamReadResult(
                    new AuthoritativeEventStream(identity, events.Count, events[0].Timestamp, events, "fixture"),
                    null));
        }
    }
}

internal sealed class ActiveProjectDirectory : Hexalith.ChatBot.Server.Adapters.Projects.IProjectDirectory
{
    public ValueTask<Hexalith.ChatBot.Server.Adapters.Projects.ProjectDirectoryAssociationResult> FindAuthorizedCandidatesAsync(
        Hexalith.ChatBot.Server.Adapters.Projects.ProjectDirectoryAssociationRequest request,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(new Hexalith.ChatBot.Server.Adapters.Projects.ProjectDirectoryAssociationResult(true,
            [.. request.Signals.Select(signal => new Hexalith.ChatBot.Server.Association.Scoring.ProjectAssociationCandidateEvidence(
                signal.ProjectId, signal.ProjectId, [signal]))], []));
}
