using Hexalith.ChatBot.Contracts.Commands;

namespace Hexalith.ChatBot.Contracts.Recovery;

/// <summary>
/// Central registry declaring stable identity, semantic equivalence, duplicate suppression, transition,
/// retry/successor behavior, and end-state test proof for every artifact family consuming a mailbox source
/// or association outcome (Story 2.13 AC7). Architecture tests enforce that no unregistered consumer type
/// can be added or activated without complete registration.
/// </summary>
public static class ArtifactFamilyDuplicateRegistry
{
    /// <summary>All registered mailbox-source and association-outcome consuming artifact families.</summary>
    public static IReadOnlyList<ArtifactFamilyDuplicateRegistration> Families { get; } =
    [
        new(
            FamilyId: "mailbox-source-intake",
            ConsumesMailboxSource: true,
            ConsumesAssociationOutcome: false,
            StableIdentityFormula: "tenant_id + mailbox_id + provider_message_id (converging on existing IntakeId)",
            SemanticEquivalenceRule: "NFC-normalized source identity, recipients, attachments, authenticity, consent, and A6 data-class contract excluding ProviderEventId/CommandId/IntakeId",
            DuplicateSuppressionRule: "Coarse lifetime MessageIntake key replays prior outcome and records Skipped duplicate_suppressed; aggregate rejects duplicate IntakeId capture",
            TransitionContract: "none -> Received (write-once); Failed -> new linked Received via RetryMailboxIntake; terminal authenticity/scope errors never reopen",
            RetryOrSuccessorBehavior: "RetryMailboxIntake follows Retry Profile v1 (8 retries; 5s->15m full jitter; owner operations-admin) and converges on SourceIntakeId",
            EndStateAssertionTest: "Hexalith.ChatBot.Server.Tests.Lifecycle.Story213RecoveryEndStateTests.RetryMailboxIntakeShouldConvergeOnSourceIdentityWithoutDuplicateArtifacts",
            ConsumerContractTypeNames:
            [
                nameof(CaptureMailboxMessageIntake),
                nameof(RetryMailboxIntake),
            ]),

        new(
            FamilyId: "participant-resolution",
            ConsumesMailboxSource: true,
            ConsumesAssociationOutcome: false,
            StableIdentityFormula: "tenant_id + resolution_id + source_participant_slot_id + expected_revision",
            SemanticEquivalenceRule: "Same immutable intake source, canonical participant slot, policy snapshot, and disposition",
            DuplicateSuppressionRule: "Coarse ParticipantResolution key + aggregate slot-state uniqueness prevent duplicate participant links or dispositions",
            TransitionContract: "none -> Resolved | Unresolved; Unresolved -> Resolved | Rejected | Quarantined; Quarantined -> new Unresolved successor via ResumeParticipantResolutionReview",
            RetryOrSuccessorBehavior: "Participant resolution Retry Profile v1 (3 retries; 2s->2m full jitter; owner project-admin); ResumeParticipantResolutionReview creates linked successor preserving Quarantined record",
            EndStateAssertionTest: "Hexalith.ChatBot.Server.Tests.Lifecycle.Story213RecoveryEndStateTests.ParticipantResolutionRecoveryShouldCreateLinkedSuccessorWithoutDuplicateState",
            ConsumerContractTypeNames:
            [
                nameof(ResolveMailboxMessageParticipants),
                nameof(MarkParticipantResolutionDisposition),
                nameof(ResumeParticipantResolutionReview),
            ]),

        new(
            FamilyId: "email-association-evaluation",
            ConsumesMailboxSource: true,
            ConsumesAssociationOutcome: true,
            StableIdentityFormula: "tenant_id + intake_id + canonical deduplicated deterministic signals (normalized kernel version with legacy receipt continuity)",
            SemanticEquivalenceRule: "Same tenant, intake, deduplicated canonical signals (ProjectId + SignalClass + SourceMailboxId/ConversationId/ThreadId/Rule), and current policy digest",
            DuplicateSuppressionRule: "Coarse AssociationScoring lifetime key + LegacyKeyHash continuity + aggregate single-association guard suppress duplicate association workflows",
            TransitionContract: "Received -> Associated | NeedsReview | Failed | Skipped; NeedsReview -> Associated | Rejected | Deferred; Deferred -> NeedsReview; terminal Rejected/Failed/Skipped never reopen",
            RetryOrSuccessorBehavior: "Association Retry Profile v1 (3 retries; 2s->2m; owner project-admin); ReprocessEmailAssociation creates linked Received successor; ResumeEmailAssociationReview rescores on F5 drift",
            EndStateAssertionTest: "Hexalith.ChatBot.Server.Tests.Lifecycle.Story213RecoveryEndStateTests.AssociationScoringAndDecisionRecoveryShouldSuppressDuplicatesAndLinkSuccessors",
            ConsumerContractTypeNames:
            [
                nameof(ScoreMailboxMessageAssociation),
                nameof(AssociateEmailToProject),
                nameof(RejectEmailProjectAssociation),
                nameof(DeferEmailProjectAssociation),
                nameof(MarkEmailAssociationNeedsReview),
                nameof(SkipEmailAssociation),
                nameof(ResumeEmailAssociationReview),
                nameof(MarkEmailAssociationFailed),
                nameof(ReprocessEmailAssociation),
                nameof(AddWorkflowResolutionAnnotation),
            ]),

        new(
            FamilyId: "association-correction-propagation",
            ConsumesMailboxSource: true,
            ConsumesAssociationOutcome: true,
            StableIdentityFormula: "tenant_id + association_id + correction_operation_id + expected_revision (deterministic workflow instance id)",
            SemanticEquivalenceRule: "Same predecessor association, prior/target projects, frozen impact manifest, and expected revision",
            DuplicateSuppressionRule: "Coarse Correction key + workflow AlreadyExists convergence + frozen per-item owner receipt idempotency prevent duplicate propagation effects",
            TransitionContract: "Associated -> Correcting -> CorrectionDelayed | Corrected; Corrected is terminal only after every frozen manifest item is acknowledged or dispositioned",
            RetryOrSuccessorBehavior: "Correction Retry Profile v1 (4 retries; 2s->2m full jitter; 30s activity lease; dead-letter; RequestFailedWorkflowRetry manual recovery)",
            EndStateAssertionTest: "Hexalith.ChatBot.Server.Tests.Lifecycle.Story213RecoveryEndStateTests.DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts",
            ConsumerContractTypeNames:
            [
                nameof(CorrectEmailProjectAssociation),
            ]),

        new(
            FamilyId: "project-conversation-message",
            ConsumesMailboxSource: true,
            ConsumesAssociationOutcome: true,
            StableIdentityFormula: "tenant_id + project_id + message_id (bounded by operation_id and source intake/association provenance)",
            SemanticEquivalenceRule: "Same project, message identity, source reference, and metadata-only payload",
            DuplicateSuppressionRule: "Coarse GovernedChat key + projection message-id deduplication prevent duplicate Project conversation messages",
            TransitionContract: "Recorded once per unique message identity; cancellation uses first-commit-wins expected revision",
            RetryOrSuccessorBehavior: "Governed chat Retry Profile v1 (2 retries; 2s then 5s); retry creates linked attempt without duplicating committed messages",
            EndStateAssertionTest: "Hexalith.ChatBot.Server.Tests.Lifecycle.Story213RecoveryEndStateTests.DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts",
            ConsumerContractTypeNames:
            [
                nameof(RecordProjectConversationMessage),
                nameof(CancelAiResponseGeneration),
            ]),

        new(
            FamilyId: "task-intent-capture",
            ConsumesMailboxSource: true,
            ConsumesAssociationOutcome: true,
            StableIdentityFormula: "tenant_id + project_id + source_message_id + task_intent_id",
            SemanticEquivalenceRule: "Same tenant, project, source message, detected intent summary, and detector version",
            DuplicateSuppressionRule: "Aggregate TaskIntentId uniqueness + terminal Duplicate disposition linking predecessor prevent duplicate task intents",
            TransitionContract: "none -> Detected | NeedsReview; either -> terminal Converted | NotActionable | Duplicate | AlreadyHandled | OutOfScope",
            RetryOrSuccessorBehavior: "Task-intent Retry Profile v1 (3 retries; 2s->2m); terminal dispositions never reopen",
            EndStateAssertionTest: "Hexalith.ChatBot.Server.Tests.Lifecycle.Story213RecoveryEndStateTests.DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts",
            ConsumerContractTypeNames:
            [
                nameof(CaptureTaskIntent),
                nameof(MarkTaskIntentDisposition),
            ]),

        new(
            FamilyId: "ai-action-proposal-and-approval",
            ConsumesMailboxSource: true,
            ConsumesAssociationOutcome: true,
            StableIdentityFormula: "tenant_id + project_id + proposal_id + single decision_slot_id per approval subject",
            SemanticEquivalenceRule: "Same canonical source message, command target, frozen digests, policy snapshot, and decision slot",
            DuplicateSuppressionRule: "Coarse AiActionProposal/ApprovalDecision/ApprovedAiActionExecution keys + single decision_slot_id suppress duplicate proposals, approvals, and executions",
            TransitionContract: "none -> AwaitingApproval -> Approved | Rejected | RevisionRequested | Cancelled; Approved -> Executing -> Succeeded | Failed | Expired; invalidated by correction",
            RetryOrSuccessorBehavior: "Approval decisions have 0 automatic retries and never retry in place; execution pre-effect retry follows Retry Profile v1 (3 retries; 2s->2m)",
            EndStateAssertionTest: "Hexalith.ChatBot.Server.Tests.Lifecycle.Story213RecoveryEndStateTests.DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts",
            ConsumerContractTypeNames:
            [
                nameof(ProposeAIAction),
                nameof(ExecuteLowRiskAIAssistance),
                nameof(DecideAiActionApproval),
                nameof(ExecuteApprovedAIAction),
                nameof(MarkAiActionProposalInvalidatedByCorrection),
            ]),

        new(
            FamilyId: "outbound-email-and-draft",
            ConsumesMailboxSource: true,
            ConsumesAssociationOutcome: true,
            StableIdentityFormula: "tenant_id + project_id + draft_id + single-shot outbound-send operation_id",
            SemanticEquivalenceRule: "Same frozen content digest, recipients, sender-authority tuple, and current human approval",
            DuplicateSuppressionRule: "Coarse OutboundDraftCreation + single-shot lifetime OutboundSend keys prevent duplicate drafts or duplicate outbound sends",
            TransitionContract: "none -> Drafted -> Sending -> Sent | Failed | SendOutcomeUnknown; Sent/SendOutcomeUnknown forbid blind retry",
            RetryOrSuccessorBehavior: "Outbound send Retry Profile v1 (2 pre-admission retries; 5s then 30s); unknown outcomes require reconciliation, never blind retry",
            EndStateAssertionTest: "Hexalith.ChatBot.Server.Tests.Lifecycle.Story213RecoveryEndStateTests.DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts",
            ConsumerContractTypeNames:
            [
                nameof(CreateOutboundDraft),
                nameof(RequestOutboundSendApproval),
                nameof(DecideOutboundApproval),
                nameof(ExecuteApprovedOutboundDraft),
            ]),

        new(
            FamilyId: "governed-command-and-retry-audit",
            ConsumesMailboxSource: true,
            ConsumesAssociationOutcome: true,
            StableIdentityFormula: "tenant_id + operation_id (+ failed_event_id + actor_id for manual retry)",
            SemanticEquivalenceRule: "Same tenant, command contract, canonical payload, and expected revision",
            DuplicateSuppressionRule: "Coarse CommandExecution/Retry keys + aggregate RetryId uniqueness + atomic audit envelope prevent duplicate command or audit decisions",
            TransitionContract: "Received -> Admitted -> Committed | Rejected | Failed; retry creates linked attempt without mutating committed outcomes",
            RetryOrSuccessorBehavior: "RequestFailedWorkflowRetry links predecessor FailedEventId to new RetryId while preserving original audit chain",
            EndStateAssertionTest: "Hexalith.ChatBot.Server.Tests.Lifecycle.Story213RecoveryEndStateTests.DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts",
            ConsumerContractTypeNames:
            [
                nameof(RequestFailedWorkflowRetry),
            ]),
    ];

    /// <summary>
    /// Validates a set of registrations and discovered consumer contract type names.
    /// Returns an empty list when every discovered consumer is registered with all mandatory declarations.
    /// </summary>
    /// <param name="registrations">The candidate registrations to validate.</param>
    /// <param name="discoveredConsumerTypeNames">All discovered types consuming mailbox source or association outcomes.</param>
    /// <returns>Human-readable violation messages; empty when valid.</returns>
    public static IReadOnlyList<string> Validate(
        IReadOnlyList<ArtifactFamilyDuplicateRegistration> registrations,
        IEnumerable<string> discoveredConsumerTypeNames)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        ArgumentNullException.ThrowIfNull(discoveredConsumerTypeNames);

        List<string> violations = [];
        HashSet<string> familyIds = new(StringComparer.Ordinal);
        Dictionary<string, string> ownerByConsumer = new(StringComparer.Ordinal);

        foreach (ArtifactFamilyDuplicateRegistration family in registrations)
        {
            if (string.IsNullOrWhiteSpace(family.FamilyId))
            {
                violations.Add("Registration has an empty FamilyId.");
                continue;
            }

            if (!familyIds.Add(family.FamilyId))
            {
                violations.Add($"Duplicate artifact family registration '{family.FamilyId}'.");
            }

            if (!family.ConsumesMailboxSource && !family.ConsumesAssociationOutcome)
            {
                violations.Add($"Family '{family.FamilyId}' must consume a mailbox source or association outcome.");
            }

            if (family.IsActivated)
            {
                if (string.IsNullOrWhiteSpace(family.StableIdentityFormula))
                {
                    violations.Add($"Family '{family.FamilyId}' is missing StableIdentityFormula.");
                }

                if (string.IsNullOrWhiteSpace(family.SemanticEquivalenceRule))
                {
                    violations.Add($"Family '{family.FamilyId}' is missing SemanticEquivalenceRule.");
                }

                if (string.IsNullOrWhiteSpace(family.DuplicateSuppressionRule))
                {
                    violations.Add($"Family '{family.FamilyId}' is missing DuplicateSuppressionRule.");
                }

                if (string.IsNullOrWhiteSpace(family.TransitionContract))
                {
                    violations.Add($"Family '{family.FamilyId}' is missing TransitionContract.");
                }

                if (string.IsNullOrWhiteSpace(family.RetryOrSuccessorBehavior))
                {
                    violations.Add($"Family '{family.FamilyId}' is missing RetryOrSuccessorBehavior.");
                }

                if (string.IsNullOrWhiteSpace(family.EndStateAssertionTest))
                {
                    violations.Add($"Family '{family.FamilyId}' is missing EndStateAssertionTest.");
                }

                if (family.ConsumerContractTypeNames is null || family.ConsumerContractTypeNames.Count == 0)
                {
                    violations.Add($"Family '{family.FamilyId}' must declare at least one consumer contract type.");
                }
            }

            if (family.ConsumerContractTypeNames is not null)
            {
                foreach (string consumer in family.ConsumerContractTypeNames)
                {
                    if (string.IsNullOrWhiteSpace(consumer))
                    {
                        violations.Add($"Family '{family.FamilyId}' contains a blank consumer contract type name.");
                        continue;
                    }

                    if (!ownerByConsumer.TryAdd(consumer, family.FamilyId))
                    {
                        violations.Add($"Consumer contract type '{consumer}' is registered in multiple families ('{ownerByConsumer[consumer]}' and '{family.FamilyId}').");
                    }
                }
            }
        }

        foreach (string discovered in discoveredConsumerTypeNames.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (!ownerByConsumer.TryGetValue(discovered, out string? familyId))
            {
                violations.Add($"Unregistered mailbox-source or association-outcome consumer '{discovered}' must be declared in ArtifactFamilyDuplicateRegistry before activation.");
            }
            else if (!registrations.Any(entry => entry.FamilyId == familyId && entry.IsActivated))
            {
                violations.Add($"Consumer '{discovered}' belongs to inactive family '{familyId}'.");
            }
        }

        return violations;
    }
}
