using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Association.Participants;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Governance.AiActor;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Governance.CommandCapability;
using Hexalith.ChatBot.Server.Governance.Conversations;
using Hexalith.ChatBot.Server.Governance.Mailbox;
using Hexalith.ChatBot.Server.Governance.Outbound;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Governance.ServiceClient;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;

namespace Hexalith.ChatBot.Server.Operations;

/// <summary>
/// Replayed state for the governed note aggregate. Reconstructed by applying the aggregate's events
/// in order; never mutated directly. Reference type with a parameterless constructor as required by
/// <see cref="Hexalith.EventStore.Client.Aggregates.EventStoreAggregate{TState}"/>.
/// </summary>
public sealed class GovernedOperationState
{
    /// <summary>The last admitted observation in an internal workflow review stream.</summary>
    public RecordWorkflowReviewTransition? WorkflowReviewTransition { get; private set; }

    /// <summary>Replays the owner observation used for causal admission.</summary>
    public void Apply(WorkflowReviewTransitionRecorded recorded)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        WorkflowReviewTransition = recorded.Transition;
    }

    private readonly HashSet<string> _participantResolutionIds = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Workflow, string Slot), ParticipantWorkflowSlot> _participantSlots = [];
    private readonly Dictionary<(string Workflow, string Slot), string> _participantSuccessors = [];

    /// <summary>Returns the current folded record for an attempt and its exact captured slot.</summary>
    internal ParticipantWorkflowSlot? FindParticipantSlot(string workflow, string slot)
        => _participantSlots.GetValueOrDefault((workflow, slot));

    /// <summary>Reports whether a quarantined attempt already has a successor.</summary>
    internal bool HasParticipantSuccessor(string workflow, string slot) => _participantSuccessors.ContainsKey((workflow, slot));

    /// <summary>Prevents an existing workflow ID from being reused as a successor.</summary>
    internal bool HasParticipantWorkflow(string workflow) => _participantSlots.Keys.Any(key => key.Workflow == workflow);
    private readonly HashSet<string> _associationIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _associationDecisionIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _associationCorrectionIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CorrectionPropagationStoreAcknowledgement> _correctionPropagationStores = new(StringComparer.Ordinal);
    private readonly HashSet<string> _correctionPropagationRequiredStores = new(StringComparer.Ordinal);
    private readonly HashSet<string> _thresholdPolicyVersions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _workflowRetryIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _projectConversationMessageIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _aiResponseCancellationIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _lowRiskAiExecutionIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _authorityGrantIds = new(StringComparer.Ordinal);

    // In-flight AI response generations, keyed "{responseId}:{generationId}" (proposal id : execution id -- the same
    // pair the project-conversation projection exposes as AiResponseProgress.ResponseId / .GenerationId). Populated when
    // a generation starts and removed when it reaches any terminal outcome, so the governed Stop/Cancel handler can bind
    // the target to a real, still-active generation instead of accepting whatever identity the client sends.
    private readonly Dictionary<string, ActiveAiResponseGeneration> _activeAiResponseGenerations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ApprovedAiActionExecutionStarted> _approvedAiExecutions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutboundDraftCreated> _outboundDrafts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutboundApprovalRequested> _outboundApprovalRequests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutboundApprovalDecisionRecorded> _outboundApprovalDecisions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutboundSendStarted> _outboundSends = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AiActionProposalRecord> _aiActionProposals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AiActionProposalInvalidatedByCorrection> _invalidatedAiActionProposals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AiActionApprovalRequested> _approvalRequests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AiActionApprovalDecisionRecorded> _approvalDecisions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TaskIntentRecord> _taskIntents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _taskIntentTransitionIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TenantPolicyChangePendingApproval> _tenantPolicyPendingApprovals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TenantPolicySnapshotActivated> _tenantPolicySnapshots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NotificationRoutingSnapshotActivated> _notificationRoutingSnapshots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MailboxSourceDisablePendingApproval> _mailboxSourceDisablePendingApprovals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MailboxSourceDisabled> _disabledMailboxSources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ServiceClientDisablePendingApproval> _serviceClientDisablePendingApprovals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ServiceClientDisabled> _disabledServiceClients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AiActorDisablePendingApproval> _aiActorDisablePendingApprovals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AiActorDisabled> _disabledAiActors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandCapabilityDisablePendingApproval> _commandCapabilityDisablePendingApprovals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandCapabilityDisabled> _disabledCommandCapabilities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutboundChannelDisablePendingApproval> _outboundChannelDisablePendingApprovals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutboundChannelDisabled> _disabledOutboundChannels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutboundChannelQuarantinePendingApproval> _outboundChannelQuarantinePendingApprovals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutboundChannelQuarantined> _quarantinedOutboundChannels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutboundChannelRateLimitConfigured> _outboundChannelRateLimits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandCapabilityQuarantinePendingApproval> _commandCapabilityQuarantinePendingApprovals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandCapabilityQuarantined> _quarantinedCommandCapabilities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AiActorQuarantinePendingApproval> _aiActorQuarantinePendingApprovals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AiActorQuarantined> _quarantinedAiActors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ServiceClientQuarantinePendingApproval> _serviceClientQuarantinePendingApprovals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ServiceClientQuarantined> _quarantinedServiceClients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MailboxSourceQuarantinePendingApproval> _mailboxSourceQuarantinePendingApprovals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MailboxSourceQuarantined> _quarantinedMailboxSources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MailboxSourceRateLimitConfigured> _mailboxSourceRateLimits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ServiceClientRateLimitConfigured> _serviceClientRateLimits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AiActorRateLimitConfigured> _aiActorRateLimits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandCapabilityRateLimitConfigured> _commandCapabilityRateLimits = new(StringComparer.Ordinal);
    private double _associationTHigh = AssociationThresholdPolicySnapshot.DefaultM0High;
    private double _associationTLow = AssociationThresholdPolicySnapshot.DefaultM0Low;
    private string _associationThresholdPolicyVersion = AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion;

    /// <summary>
    /// Gets a value indicating whether a governed note has already been recorded for this aggregate.
    /// </summary>
    public bool IsRecorded { get; private set; }

    /// <summary>The latest persisted authority issuance on this exact stream.</summary>
    public ChatBotAuthorityGranted? CurrentAuthorityGrant { get; private set; }

    /// <summary>Whether the latest authority issuance has been revoked.</summary>
    public bool AuthorityGrantRevoked { get; private set; }

    /// <summary>All issuance identifiers ever used on this exact authority stream.</summary>
    public IReadOnlySet<string> AuthorityGrantIds => _authorityGrantIds;

    /// <summary>Highest rotation generation persisted on this exact authority stream.</summary>
    public int AuthorityRotationGeneration { get; private set; }

    /// <summary>
    /// Gets the ULID of the recorded governed note, or <see langword="null"/> before recording.
    /// </summary>
    public string? NoteId { get; private set; }

    public bool IsMailboxIntakeCaptured { get; private set; }

    public string? MailboxIntakeId { get; private set; }

    /// <summary>Current source intake stream revision incremented by capture and linked retry attempts.</summary>
    public long MailboxIntakeRevision { get; private set; }

    /// <summary>Number of linked immutable mailbox intake retry attempts recorded on this source stream.</summary>
    public int MailboxIntakeRetryCount { get; private set; }

    /// <summary>Set of recorded mailbox intake retry attempt ULIDs.</summary>
    public IReadOnlySet<string> MailboxIntakeRetryIds => _mailboxIntakeRetryIds;

    /// <summary>Latest linked mailbox intake retry attempt ULID.</summary>
    public string? LastMailboxIntakeRetryId { get; private set; }

    /// <summary>Latest retryable mailbox intake failure reason code.</summary>
    public string? LastMailboxIntakeFailureReasonCode { get; private set; }

    /// <summary>Retry Profile version recorded on the latest mailbox intake retry attempt.</summary>
    public string? MailboxIntakeRetryProfileVersion { get; private set; }

    /// <summary>Scheduled UTC next retry instant from the latest mailbox intake retry attempt.</summary>
    public DateTimeOffset? LastMailboxIntakeNextRetryAtUtc { get; private set; }

    private readonly HashSet<string> _mailboxIntakeRetryIds = new(StringComparer.Ordinal);

    /// <summary>Gets the write-once immutable mailbox source record captured on this stream, if any.</summary>
    public MailboxSourceRecord? MailboxSourceRecord { get; private set; }

    public IReadOnlySet<string> ParticipantResolutionIds => _participantResolutionIds;

    public IReadOnlySet<string> AssociationIds => _associationIds;

    public IReadOnlySet<string> AssociationDecisionIds => _associationDecisionIds;

    public IReadOnlySet<string> AssociationCorrectionIds => _associationCorrectionIds;

    public IReadOnlySet<string> WorkflowRetryIds => _workflowRetryIds;

    public IReadOnlySet<string> ProjectConversationMessageIds => _projectConversationMessageIds;

    public IReadOnlySet<string> AiResponseCancellationIds => _aiResponseCancellationIds;

    public IReadOnlySet<string> LowRiskAiExecutionIds => _lowRiskAiExecutionIds;

    public IReadOnlyDictionary<string, ActiveAiResponseGeneration> ActiveAiResponseGenerations => _activeAiResponseGenerations;

    /// <summary>Gets the still-active generation for a response/generation pair, or null when none is in flight.</summary>
    public ActiveAiResponseGeneration? FindActiveAiResponseGeneration(string responseId, string generationId)
        => _activeAiResponseGenerations.TryGetValue(AiResponseGenerationKey(responseId, generationId), out ActiveAiResponseGeneration? active)
            ? active
            : null;

    internal static string AiResponseGenerationKey(string responseId, string generationId)
        => $"{responseId}:{generationId}";

    public IReadOnlyDictionary<string, ApprovedAiActionExecutionStarted> ApprovedAiExecutions => _approvedAiExecutions;

    public IReadOnlyDictionary<string, OutboundDraftCreated> OutboundDrafts => _outboundDrafts;

    public IReadOnlyDictionary<string, OutboundApprovalRequested> OutboundApprovalRequests => _outboundApprovalRequests;

    public IReadOnlyDictionary<string, OutboundApprovalDecisionRecorded> OutboundApprovalDecisions => _outboundApprovalDecisions;

    public IReadOnlyDictionary<string, OutboundSendStarted> OutboundSends => _outboundSends;

    public IReadOnlyDictionary<string, AiActionProposalRecord> AiActionProposals => _aiActionProposals;

    public IReadOnlyDictionary<string, AiActionProposalInvalidatedByCorrection> InvalidatedAiActionProposals => _invalidatedAiActionProposals;

    public IReadOnlyDictionary<string, AiActionApprovalRequested> ApprovalRequests => _approvalRequests;

    public IReadOnlyDictionary<string, AiActionApprovalDecisionRecorded> ApprovalDecisions => _approvalDecisions;

    public IReadOnlySet<string> TaskIntentIds => _taskIntents.Keys.ToHashSet(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, TaskIntentRecord> TaskIntents => _taskIntents;

    public IReadOnlyDictionary<string, string> TaskIntentTransitionIds => _taskIntentTransitionIds;

    public AssociationDecisionSourceSnapshot? AssociationDecisionSource { get; private set; }

    public IReadOnlyDictionary<string, TenantPolicyChangePendingApproval> TenantPolicyPendingApprovals => _tenantPolicyPendingApprovals;

    public IReadOnlyDictionary<string, TenantPolicySnapshotActivated> TenantPolicySnapshots => _tenantPolicySnapshots;

    public IReadOnlyDictionary<string, NotificationRoutingSnapshotActivated> NotificationRoutingSnapshots => _notificationRoutingSnapshots;

    public IReadOnlyDictionary<string, MailboxSourceDisablePendingApproval> MailboxSourceDisablePendingApprovals => _mailboxSourceDisablePendingApprovals;

    public IReadOnlyDictionary<string, MailboxSourceDisabled> DisabledMailboxSources => _disabledMailboxSources;

    public IReadOnlyDictionary<string, ServiceClientDisablePendingApproval> ServiceClientDisablePendingApprovals => _serviceClientDisablePendingApprovals;

    public IReadOnlyDictionary<string, ServiceClientDisabled> DisabledServiceClients => _disabledServiceClients;

    public IReadOnlyDictionary<string, AiActorDisablePendingApproval> AiActorDisablePendingApprovals => _aiActorDisablePendingApprovals;

    public IReadOnlyDictionary<string, AiActorDisabled> DisabledAiActors => _disabledAiActors;

    public IReadOnlyDictionary<string, CommandCapabilityDisablePendingApproval> CommandCapabilityDisablePendingApprovals => _commandCapabilityDisablePendingApprovals;

    public IReadOnlyDictionary<string, CommandCapabilityDisabled> DisabledCommandCapabilities => _disabledCommandCapabilities;

    public IReadOnlyDictionary<string, OutboundChannelDisablePendingApproval> OutboundChannelDisablePendingApprovals => _outboundChannelDisablePendingApprovals;

    public IReadOnlyDictionary<string, OutboundChannelDisabled> DisabledOutboundChannels => _disabledOutboundChannels;

    public IReadOnlyDictionary<string, OutboundChannelQuarantinePendingApproval> OutboundChannelQuarantinePendingApprovals => _outboundChannelQuarantinePendingApprovals;

    public IReadOnlyDictionary<string, OutboundChannelQuarantined> QuarantinedOutboundChannels => _quarantinedOutboundChannels;

    /// <summary>
    /// Gets the per-(tenant × outbound-channel) send rate-limit budgets, keyed by safe
    /// <see cref="OutboundChannelRateLimitConfigured.OutboundChannelRef"/> (the <c>AdapterRef</c> token). Each entry
    /// is independent (NFR30 isolation): one outbound channel's budget never affects a sibling channel's, an actor's,
    /// or another tenant's.
    /// </summary>
    public IReadOnlyDictionary<string, OutboundChannelRateLimitConfigured> OutboundChannelRateLimits => _outboundChannelRateLimits;

    public IReadOnlyDictionary<string, CommandCapabilityQuarantinePendingApproval> CommandCapabilityQuarantinePendingApprovals => _commandCapabilityQuarantinePendingApprovals;

    public IReadOnlyDictionary<string, CommandCapabilityQuarantined> QuarantinedCommandCapabilities => _quarantinedCommandCapabilities;

    public IReadOnlyDictionary<string, AiActorQuarantinePendingApproval> AiActorQuarantinePendingApprovals => _aiActorQuarantinePendingApprovals;

    public IReadOnlyDictionary<string, AiActorQuarantined> QuarantinedAiActors => _quarantinedAiActors;

    public IReadOnlyDictionary<string, ServiceClientQuarantinePendingApproval> ServiceClientQuarantinePendingApprovals => _serviceClientQuarantinePendingApprovals;

    public IReadOnlyDictionary<string, ServiceClientQuarantined> QuarantinedServiceClients => _quarantinedServiceClients;

    public IReadOnlyDictionary<string, MailboxSourceQuarantinePendingApproval> MailboxSourceQuarantinePendingApprovals => _mailboxSourceQuarantinePendingApprovals;

    public IReadOnlyDictionary<string, MailboxSourceQuarantined> QuarantinedMailboxSources => _quarantinedMailboxSources;

    /// <summary>
    /// Gets the per-source rate-limit budgets, keyed by safe <see cref="MailboxSourceRateLimitConfigured.MailboxSourceRef"/>.
    /// Each entry is independent (NFR30 isolation): one source's budget never affects a sibling source's.
    /// </summary>
    public IReadOnlyDictionary<string, MailboxSourceRateLimitConfigured> MailboxSourceRateLimits => _mailboxSourceRateLimits;

    /// <summary>
    /// Gets the per-service-client rate-limit budgets, keyed by safe <see cref="ServiceClientRateLimitConfigured.ServiceClientRef"/>.
    /// Each entry is independent (NFR30 isolation): one client's budget never affects a sibling client's.
    /// </summary>
    public IReadOnlyDictionary<string, ServiceClientRateLimitConfigured> ServiceClientRateLimits => _serviceClientRateLimits;

    /// <summary>
    /// Gets the per-AI-actor rate-limit budgets, keyed by safe <see cref="AiActorRateLimitConfigured.AiActorRef"/>.
    /// Each entry is independent (NFR30 isolation): one AI actor's budget never affects a sibling AI actor's, a
    /// service client's, or another tenant's.
    /// </summary>
    public IReadOnlyDictionary<string, AiActorRateLimitConfigured> AiActorRateLimits => _aiActorRateLimits;

    /// <summary>
    /// Gets the per-(tenant × command-type) command-capability rate-limit budgets, keyed by safe
    /// <see cref="CommandCapabilityRateLimitConfigured.CommandCapabilityRef"/> (the command type name). Each entry
    /// is independent (NFR30 isolation): one command type's budget never affects a sibling command type's, an
    /// actor's, or another tenant's.
    /// </summary>
    public IReadOnlyDictionary<string, CommandCapabilityRateLimitConfigured> CommandCapabilityRateLimits => _commandCapabilityRateLimits;

    /// <summary>Revision of the last disposition or correction, stable across notes and propagation progress.</summary>
    public long? LastAssociationDecisionSourceVersion { get; private set; }

    /// <summary>Proof carried by the latest correction, separate from the immutable scoring snapshot.</summary>
    internal string? CurrentCorrectionFingerprint { get; private set; }

    public LifecycleState? AssociationLifecycleState { get; private set; }

    public string? CurrentAssociationProjectId { get; private set; }

    public string? CurrentAssociationProjectDisplayName { get; private set; }

    public string? PriorAssociationProjectId { get; private set; }

    public string? PredecessorAssociationId { get; private set; }

    public string? SupersedesAssociationId { get; private set; }

    /// <summary>Reserved or linked successor association workflow ULID for a terminal skip or reprocess.</summary>
    public string? AssociationSuccessorId { get; private set; }

    /// <summary>Latest typed failure reason code on a terminal <c>Failed</c> association.</summary>
    public string? LastAssociationFailureReasonCode { get; private set; }

    /// <summary>Total attempts recorded on a terminal <c>Failed</c> association.</summary>
    public int? LastAssociationAttemptCount { get; private set; }

    /// <summary>Retry Profile version recorded on a failed association.</summary>
    public string? AssociationRetryProfileVersion { get; private set; }

    /// <summary>True when the latest resume rescored the immutable capture after candidate snapshot drift.</summary>
    public bool AssociationRescoredOnResume { get; private set; }

    private readonly List<MailboxAssociationCorrectionStoreInvalidated> _correctionAttempts = [];
    private bool _requiresCorrectionManifest;

    /// <summary>All committed attempts, including failed attempts superseded by later successes.</summary>
    public IReadOnlyList<MailboxAssociationCorrectionStoreInvalidated> CorrectionAttempts => _correctionAttempts;

    /// <summary>Immutable owner obligations bound when the correction entered Correcting.</summary>
    public CorrectionImpactManifest? CorrectionImpactManifest { get; private set; }

    /// <summary>First recorded P2 breach for this generation, retained across late completion.</summary>
    public MailboxAssociationCorrectionPropagationDelayed? CorrectionIncident { get; private set; }

    public string? CorrectionPropagationCorrectionId { get; private set; }

    public string? CorrectionPropagationWorkflowInstanceId { get; private set; }

    public long? CorrectionPropagationSourceVersion { get; private set; }

    public DateTimeOffset? CorrectionPropagationStartedAtUtc { get; private set; }

    public DateTimeOffset? CorrectionPropagationCompletedAtUtc { get; private set; }

    public DateTimeOffset? CorrectionPropagationEstimatedCompletionAtUtc { get; private set; }

    public bool IsCorrectionPropagationDelayed { get; private set; }

    public string? CorrectionPropagationResponsibleOwnerRole { get; private set; }

    public string? CorrectionPropagationNextSafeAction { get; private set; }

    public IReadOnlyDictionary<string, CorrectionPropagationStoreAcknowledgement> CorrectionPropagationStores => _correctionPropagationStores;

    public IReadOnlySet<string> CorrectionPropagationRequiredStores => _correctionPropagationRequiredStores;

    public int CorrectionPropagationCompletedStoreCount => _correctionPropagationStores.Values.Count(static ack => ack.IsSuccessful);

    public int CorrectionPropagationRequiredStoreCount => _correctionPropagationRequiredStores.Count;

    public IReadOnlySet<string> ThresholdPolicyVersions => _thresholdPolicyVersions;

    public double AssociationTHigh => _associationTHigh;

    public double AssociationTLow => _associationTLow;

    public string AssociationThresholdPolicyVersion => _associationThresholdPolicyVersion;

    /// <summary>Gets the applied EventStore sequence of the event most recently replayed onto this state.</summary>
    public long LastAppliedSourceVersion { get; private set; }

    /// <summary>Records the EventStore sequence of the event currently being applied.</summary>
    private void NoteApplied() => LastAppliedSourceVersion = checked(LastAppliedSourceVersion + 1);

    /// <summary>Applies an exact owner grant from EventStore replay.</summary>
    public void Apply(ChatBotAuthorityGranted e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _authorityGrantIds.Add(e.GrantId);
        CurrentAuthorityGrant = e;
        AuthorityGrantRevoked = false;
        int generation = e.ServiceGrant?.RotationGeneration
            ?? (e.ServiceGrant?.ClientClass == ServiceClientClass.MailboxIngestion ? 1 : 0);
        if (generation > AuthorityRotationGeneration)
        {
            AuthorityRotationGeneration = generation;
        }
    }

    /// <summary>Applies revocation only to the current matching issuance.</summary>
    public void Apply(ChatBotAuthorityRevoked e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (string.Equals(CurrentAuthorityGrant?.GrantId, e.GrantId, StringComparison.Ordinal))
        {
            AuthorityGrantRevoked = true;
        }
    }

    /// <summary>A rejected authority change records an attempt without changing current authority.</summary>
    public void Apply(ChatBotAuthorityChangeRejected e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
    }

    /// <summary>
    /// Applies the recorded-note event. Idempotent on replay: a duplicate event leaves state unchanged.
    /// </summary>
    /// <param name="e">The recorded-note event.</param>
    public void Apply(GovernedNoteRecorded e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (IsRecorded)
        {
            return;
        }

        IsRecorded = true;
        NoteId = e.NoteId;
    }

    public void Apply(MailboxMessageIntakeCaptured e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (IsMailboxIntakeCaptured)
        {
            return;
        }

        IsMailboxIntakeCaptured = true;
        MailboxIntakeId = e.IntakeId;
        MailboxIntakeRevision++;
        MailboxSourceRecord = Association.Intake.MailboxSourceRecord.FromCaptured(e);
    }

    /// <summary>Folds a linked immutable mailbox intake retry attempt converging on the source identity.</summary>
    public void Apply(MailboxIntakeRetryStarted e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_mailboxIntakeRetryIds.Add(e.RetryIntakeId))
        {
            return;
        }

        MailboxIntakeId ??= e.SourceIntakeId;
        MailboxIntakeRetryMailboxId ??= e.MailboxId;
        MailboxIntakeRetryProviderMessageId ??= e.ProviderMessageId;
        MailboxIntakeRevision++;
        MailboxIntakeRetryCount++;
        LastMailboxIntakeRetryId = e.RetryIntakeId;
        LastMailboxIntakeFailureReasonCode = e.FailureReasonCode;
        MailboxIntakeRetryProfileVersion = e.RetryProfileVersion;
        LastMailboxIntakeNextRetryAtUtc = e.NextRetryAtUtc;
    }

    public string? MailboxIntakeRetryMailboxId { get; private set; }

    public string? MailboxIntakeRetryProviderMessageId { get; private set; }

    public bool IsReprocessedReceived { get; private set; }

    public void Apply(WorkflowRetryRequested e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _ = _workflowRetryIds.Add(e.RetryId);
    }

    public void Apply(ProjectConversationMessageAppended e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _ = _projectConversationMessageIds.Add(e.MessageId);
    }

    public void Apply(AiResponseGenerationCancellationRequested e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _ = _aiResponseCancellationIds.Add(e.CancellationId);
        string key = AiResponseGenerationKey(e.ResponseId, e.GenerationId);
        if (_activeAiResponseGenerations.TryGetValue(key, out ActiveAiResponseGeneration? generation))
        {
            _activeAiResponseGenerations[key] = generation with
            {
                Status = "cancelling",
                CancellationId = e.CancellationId,
            };
        }
    }

    public void Apply(AiResponseGenerationCancellationConfirmed e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        CompleteAiResponseGeneration(e.ResponseId, e.GenerationId);
    }

    public void Apply(AiResponseGenerationCancellationFailed e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        string key = AiResponseGenerationKey(e.ResponseId, e.GenerationId);
        if (_activeAiResponseGenerations.TryGetValue(key, out ActiveAiResponseGeneration? generation) &&
            string.Equals(generation.CancellationId, e.CancellationId, StringComparison.Ordinal))
        {
            _activeAiResponseGenerations[key] = generation with
            {
                Status = "active",
                CancellationId = null,
            };
        }
    }

    public void Apply(TaskIntentCaptured e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        UpsertTaskIntent(e.Record);
    }

    public void Apply(TaskIntentConvertedToAiActionProposal e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        UpsertTaskIntent(e.TaskIntent);
        _aiActionProposals[e.Proposal.ProposalId] = e.Proposal;
        if (!string.IsNullOrWhiteSpace(e.TaskIntent.TransitionId))
        {
            _taskIntentTransitionIds[e.TaskIntent.TransitionId] = e.TaskIntent.TaskIntentId;
        }
    }

    public void Apply(AiActionProposalInvalidatedByCorrection e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_invalidatedAiActionProposals.TryGetValue(e.ProposalId, out AiActionProposalInvalidatedByCorrection? existing) ||
            e.EvidenceSnapshotSourceVersion >= existing.EvidenceSnapshotSourceVersion)
        {
            _invalidatedAiActionProposals[e.ProposalId] = e;
        }
    }

    public void Apply(TaskIntentDispositionMarked e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        UpsertTaskIntent(e.TaskIntent);
        if (!string.IsNullOrWhiteSpace(e.TaskIntent.TransitionId))
        {
            _taskIntentTransitionIds[e.TaskIntent.TransitionId] = e.TaskIntent.TaskIntentId;
        }
    }

    public void Apply(LowRiskAiAssistanceExecutionStarted e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _ = _lowRiskAiExecutionIds.Add(e.ExecutionId);

        // A started low-risk assistance execution IS the in-flight AI response the project-conversation surface renders
        // as non-terminal "rendering" progress, so it is the generation the Stop control can act on.
        _activeAiResponseGenerations[AiResponseGenerationKey(e.ProposalId, e.ExecutionId)] = new ActiveAiResponseGeneration(
            e.ProposalId,
            e.ExecutionId,
            e.ProjectId,
            LastAppliedSourceVersion,
            e.CorrelationId,
            e.TenantId,
            e.ConversationId ?? e.ProjectId);
    }

    public void Apply(LowRiskAiAssistanceRoutedToApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _ = _lowRiskAiExecutionIds.Add(e.Record.ExecutionId);
        CompleteAiResponseGeneration(e.Record.ProposalId, e.Record.ExecutionId);
    }

    public void Apply(LowRiskAiAssistanceExecutionSucceeded e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        CompleteAiResponseGeneration(e.Record.ProposalId, e.Record.ExecutionId);
    }

    public void Apply(LowRiskAiAssistanceExecutionFailed e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        CompleteAiResponseGeneration(e.Record.ProposalId, e.Record.ExecutionId);
    }

    private void CompleteAiResponseGeneration(string proposalId, string executionId)
        => _activeAiResponseGenerations.Remove(AiResponseGenerationKey(proposalId, executionId));

    public void Apply(ApprovedAiActionExecutionStarted e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_approvedAiExecutions.ContainsKey(e.ExecutionId))
        {
            _approvedAiExecutions[e.ExecutionId] = e;
        }
    }

    public void Apply(OutboundDraftCreated e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_outboundDrafts.ContainsKey(e.DraftId))
        {
            _outboundDrafts[e.DraftId] = e;
        }
    }

    public void Apply(OutboundApprovalRequested e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_outboundApprovalRequests.TryGetValue(e.ApprovalId, out OutboundApprovalRequested? existing) ||
            e.SourceVersion >= existing.SourceVersion)
        {
            _outboundApprovalRequests[e.ApprovalId] = e;
        }
    }

    public void Apply(OutboundApprovalDecisionRecorded e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_outboundApprovalDecisions.TryGetValue(e.ApprovalId, out OutboundApprovalDecisionRecorded? existing) ||
            e.SourceVersion >= existing.SourceVersion)
        {
            _outboundApprovalDecisions[e.ApprovalId] = e;
        }
    }

    public void Apply(OutboundSendStarted e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_outboundSends.ContainsKey(e.SendKey))
        {
            _outboundSends[e.SendKey] = e;
        }
    }

    public void Apply(AiActionApprovalRequested e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_approvalRequests.TryGetValue(e.ApprovalId, out AiActionApprovalRequested? existing) ||
            e.SourceVersion >= existing.SourceVersion)
        {
            _approvalRequests[e.ApprovalId] = e;
        }
    }

    public void Apply(AiActionApprovalDecisionRecorded e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_approvalDecisions.TryGetValue(e.ApprovalId, out AiActionApprovalDecisionRecorded? existing) ||
            e.SourceVersion >= existing.SourceVersion)
        {
            _approvalDecisions[e.ApprovalId] = e;
        }
    }

    public void Apply(TenantPolicyChangePendingApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_tenantPolicyPendingApprovals.ContainsKey(e.PolicyChangeId))
        {
            _tenantPolicyPendingApprovals[e.PolicyChangeId] = e;
        }
    }

    public void Apply(TenantPolicySnapshotActivated e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _tenantPolicySnapshots[e.ActivatedPolicySnapshotId] = e;
        _ = _tenantPolicyPendingApprovals.Remove(e.PolicyChangeId);
    }

    public void Apply(NotificationRoutingSnapshotActivated e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _notificationRoutingSnapshots[e.ActivatedRoutingSnapshotId] = e;
    }

    public void Apply(MailboxSourceDisablePendingApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_mailboxSourceDisablePendingApprovals.ContainsKey(e.DisableChangeId))
        {
            _mailboxSourceDisablePendingApprovals[e.DisableChangeId] = e;
        }
    }

    public void Apply(MailboxSourceDisabled e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _disabledMailboxSources[e.MailboxSourceRef] = e;
        _ = _mailboxSourceDisablePendingApprovals.Remove(e.DisableChangeId);
    }

    public void Apply(ServiceClientDisablePendingApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_serviceClientDisablePendingApprovals.ContainsKey(e.DisableChangeId))
        {
            _serviceClientDisablePendingApprovals[e.DisableChangeId] = e;
        }
    }

    public void Apply(ServiceClientDisabled e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _disabledServiceClients[e.ServiceClientRef] = e;
        _ = _serviceClientDisablePendingApprovals.Remove(e.DisableChangeId);
    }

    public void Apply(AiActorDisablePendingApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_aiActorDisablePendingApprovals.ContainsKey(e.DisableChangeId))
        {
            _aiActorDisablePendingApprovals[e.DisableChangeId] = e;
        }
    }

    public void Apply(AiActorDisabled e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _disabledAiActors[e.AiActorRef] = e;
        _ = _aiActorDisablePendingApprovals.Remove(e.DisableChangeId);
    }

    public void Apply(CommandCapabilityDisablePendingApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_commandCapabilityDisablePendingApprovals.ContainsKey(e.DisableChangeId))
        {
            _commandCapabilityDisablePendingApprovals[e.DisableChangeId] = e;
        }
    }

    public void Apply(CommandCapabilityDisabled e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _disabledCommandCapabilities[e.CommandCapabilityRef] = e;
        _ = _commandCapabilityDisablePendingApprovals.Remove(e.DisableChangeId);
    }

    public void Apply(OutboundChannelDisablePendingApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_outboundChannelDisablePendingApprovals.ContainsKey(e.DisableChangeId))
        {
            _outboundChannelDisablePendingApprovals[e.DisableChangeId] = e;
        }
    }

    public void Apply(OutboundChannelDisabled e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _disabledOutboundChannels[e.OutboundChannelRef] = e;
        _ = _outboundChannelDisablePendingApprovals.Remove(e.DisableChangeId);
    }

    public void Apply(OutboundChannelQuarantinePendingApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_outboundChannelQuarantinePendingApprovals.ContainsKey(e.QuarantineChangeId))
        {
            _outboundChannelQuarantinePendingApprovals[e.QuarantineChangeId] = e;
        }
    }

    public void Apply(OutboundChannelQuarantined e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _quarantinedOutboundChannels[e.OutboundChannelRef] = e;
        _ = _outboundChannelQuarantinePendingApprovals.Remove(e.QuarantineChangeId);
    }

    public void Apply(OutboundChannelRateLimitConfigured e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _outboundChannelRateLimits[e.OutboundChannelRef] = e;
    }

    public void Apply(CommandCapabilityQuarantinePendingApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_commandCapabilityQuarantinePendingApprovals.ContainsKey(e.QuarantineChangeId))
        {
            _commandCapabilityQuarantinePendingApprovals[e.QuarantineChangeId] = e;
        }
    }

    public void Apply(CommandCapabilityQuarantined e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _quarantinedCommandCapabilities[e.CommandCapabilityRef] = e;
        _ = _commandCapabilityQuarantinePendingApprovals.Remove(e.QuarantineChangeId);
    }

    public void Apply(AiActorQuarantinePendingApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_aiActorQuarantinePendingApprovals.ContainsKey(e.QuarantineChangeId))
        {
            _aiActorQuarantinePendingApprovals[e.QuarantineChangeId] = e;
        }
    }

    public void Apply(AiActorQuarantined e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _quarantinedAiActors[e.AiActorRef] = e;
        _ = _aiActorQuarantinePendingApprovals.Remove(e.QuarantineChangeId);
    }

    public void Apply(ServiceClientQuarantinePendingApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_serviceClientQuarantinePendingApprovals.ContainsKey(e.QuarantineChangeId))
        {
            _serviceClientQuarantinePendingApprovals[e.QuarantineChangeId] = e;
        }
    }

    public void Apply(ServiceClientQuarantined e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _quarantinedServiceClients[e.ServiceClientRef] = e;
        _ = _serviceClientQuarantinePendingApprovals.Remove(e.QuarantineChangeId);
    }

    public void Apply(MailboxSourceQuarantinePendingApproval e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (!_mailboxSourceQuarantinePendingApprovals.ContainsKey(e.QuarantineChangeId))
        {
            _mailboxSourceQuarantinePendingApprovals[e.QuarantineChangeId] = e;
        }
    }

    public void Apply(MailboxSourceQuarantined e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _quarantinedMailboxSources[e.MailboxSourceRef] = e;
        _ = _mailboxSourceQuarantinePendingApprovals.Remove(e.QuarantineChangeId);
    }

    public void Apply(MailboxSourceRateLimitConfigured e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _mailboxSourceRateLimits[e.MailboxSourceRef] = e;
    }

    public void Apply(ServiceClientRateLimitConfigured e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _serviceClientRateLimits[e.ServiceClientRef] = e;
    }

    public void Apply(AiActorRateLimitConfigured e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _aiActorRateLimits[e.AiActorRef] = e;
    }

    public void Apply(CommandCapabilityRateLimitConfigured e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _commandCapabilityRateLimits[e.CommandCapabilityRef] = e;
    }

    public void Apply(MailboxParticipantResolved e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _ = _participantResolutionIds.Add(e.ResolutionId);
        string workflow = e.ParticipantWorkflowId ?? e.ResolutionId;
        var key = (workflow, e.SourceParticipantId);
        var previous = _participantSlots.GetValueOrDefault(key);
        _participantSlots[key] = new(e.ResolutionId, e.IntakeId, e.SourceParticipantId, workflow, e.SourceMailboxId,
            e.EvidenceReference, e.EvidenceFingerprint, ParticipantResolutionStatus.Resolved, e.Observation,
            previous?.PredecessorWorkflowId, previous?.FreshEvidenceRef, e.SourceRole ?? previous?.SourceRole);
    }

    public void Apply(MailboxParticipantUnresolved e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _ = _participantResolutionIds.Add(e.ResolutionId);
        string workflow = e.ParticipantWorkflowId ?? e.ResolutionId;
        var key = (workflow, e.SourceParticipantId);
        var previous = _participantSlots.GetValueOrDefault(key);
        _participantSlots[key] = new(e.ResolutionId, e.IntakeId, e.SourceParticipantId,
            workflow, e.SourceMailboxId, e.EvidenceReference, e.EvidenceFingerprint, ParticipantResolutionStatus.Unresolved,
            e.Observation, previous?.PredecessorWorkflowId, previous?.FreshEvidenceRef, e.SourceRole ?? previous?.SourceRole);
    }

    /// <summary>Replays the terminal or quarantined disposition of the exact slot.</summary>
    public void Apply(ParticipantResolutionDispositioned disposition)
    {
        ArgumentNullException.ThrowIfNull(disposition);
        NoteApplied();
        var key = (disposition.ParticipantWorkflowId, disposition.SourceParticipantId);
        if (_participantSlots.TryGetValue(key, out ParticipantWorkflowSlot? previous))
        {
            _participantSlots[key] = previous with { Status = disposition.Status };
        }
    }

    /// <summary>Replays the successor and link without changing its quarantined predecessor.</summary>
    public void Apply(ParticipantResolutionResumed resumed)
    {
        ArgumentNullException.ThrowIfNull(resumed);
        NoteApplied();
        _participantSuccessors[(resumed.PredecessorWorkflowId, resumed.SourceParticipantId)] = resumed.ParticipantWorkflowId;
        ParticipantWorkflowSlot? predecessor = _participantSlots.GetValueOrDefault((resumed.PredecessorWorkflowId, resumed.SourceParticipantId));
        _participantSlots[(resumed.ParticipantWorkflowId, resumed.SourceParticipantId)] = new(
            resumed.ResolutionId, resumed.IntakeId, resumed.SourceParticipantId, resumed.ParticipantWorkflowId,
            resumed.SourceMailboxId, resumed.EvidenceReference, resumed.EvidenceFingerprint, ParticipantResolutionStatus.Unresolved,
            resumed.Observation, resumed.PredecessorWorkflowId, resumed.FreshEvidenceRef,
            resumed.SourceRole ?? predecessor?.SourceRole);
    }

    /// <summary>Original scoring operation, cleared by any intervening association disposition.</summary>
    public AssociationRoutingAudit? PendingAssociation { get; private set; }

    public void Apply(MailboxAssociationCandidatesGenerated e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        PendingAssociation = null;
        IsReprocessedReceived = false;
        _ = _associationIds.Add(e.AssociationId);
        AssociationDecisionSource = new AssociationDecisionSourceSnapshot(
            e.AssociationId,
            e.IntakeId,
            e.TenantId,
            e.SourceMailboxId,
            e.SourceConversationId,
            e.SourceThreadId,
            e.Candidates,
            e.Exclusions,
            e.LifecycleState,
            e.ConfidenceScore,
            e.ThresholdBand,
            e.ReasonCodes,
            e.ThresholdPolicyVersion,
            e.DerivationKernelVersion,
            e.DetectedAt,
            e.RedactionState,
            e.RetentionClass,
            e.SourceVersion,
            e.SchemaVersion,
            e.CorrelationId, e.RoutingAudit?.CaptureDigest, e.RoutingAudit?.CaptureVersion ?? 0, e.RoutingAudit?.PolicyDigest, e.Thresholds, e.RoutingAudit?.RequiredEvidence,
            e.RoutingAudit?.OwnerConversationAmbiguous);
        AssociationLifecycleState = e.LifecycleState;
    }

    public void Apply(MailboxEmailAssociatedToProject e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        PendingAssociation = null;
        IsReprocessedReceived = false;
        _ = _associationIds.Add(e.AssociationId);
        AssociationDecisionSource = new AssociationDecisionSourceSnapshot(
            e.AssociationId,
            e.IntakeId,
            e.TenantId,
            e.SourceMailboxId,
            e.SourceConversationId,
            e.SourceThreadId,
            e.EvidenceRefs is { Count: > 0 }
                ? [new(e.ProjectId, e.ProjectDisplayName, e.ConfidenceScore, 1, e.ReasonCodes,
                    e.EvidenceRefs, e.ConfidenceInputs, true)]
                : [],
            e.Exclusions ?? [],
            LifecycleState.Associated,
            e.ConfidenceScore,
            e.ThresholdBand,
            e.ReasonCodes,
            e.ThresholdPolicyVersion,
            e.DerivationKernelVersion,
            e.DetectedAt,
            e.RedactionState,
            e.RetentionClass,
            e.SourceVersion,
            e.SchemaVersion,
            e.CorrelationId, e.RoutingAudit?.CaptureDigest, e.RoutingAudit?.CaptureVersion ?? 0, e.RoutingAudit?.PolicyDigest, null, e.RoutingAudit?.RequiredEvidence,
            e.RoutingAudit?.OwnerConversationAmbiguous);
        AssociationLifecycleState = LifecycleState.Associated;
        CurrentAssociationProjectId = e.ProjectId;
        CurrentAssociationProjectDisplayName = e.ProjectDisplayName;
        LastAssociationDecisionSourceVersion = e.SourceVersion;
    }

    public void Apply(MailboxAssociationScoringFailedClosed e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        IsReprocessedReceived = false;
        PendingAssociation = e.RoutingAudit is { Pending: true } && e.LifecycleState == LifecycleState.NeedsReview
            ? e.RoutingAudit : null;
        _ = _associationIds.Add(e.AssociationId);
        AssociationDecisionSource = new AssociationDecisionSourceSnapshot(
            e.AssociationId,
            e.IntakeId,
            e.TenantId,
            e.SourceMailboxId,
            e.SourceConversationId,
            e.SourceThreadId,
            [],
            e.Exclusions,
            e.LifecycleState,
            e.ConfidenceScore,
            e.ThresholdBand,
            e.ReasonCodes,
            e.ThresholdPolicyVersion,
            e.DerivationKernelVersion,
            e.DetectedAt,
            e.RedactionState,
            e.RetentionClass,
            e.SourceVersion,
            e.SchemaVersion,
            e.CorrelationId, e.RoutingAudit?.CaptureDigest, e.RoutingAudit?.CaptureVersion ?? 0, e.RoutingAudit?.PolicyDigest, null, e.RoutingAudit?.RequiredEvidence,
            e.RoutingAudit?.OwnerConversationAmbiguous);
        AssociationLifecycleState = e.LifecycleState;
    }


    private readonly Dictionary<string, AssociationDecisionAudit> _decisionHistory = new(StringComparer.Ordinal);
    private readonly List<MailboxAssociationAnnotated> _annotations = [];

    /// <summary>Decision proofs keyed by canonical envelope, across all review rounds.</summary>
    public IReadOnlyDictionary<string, AssociationDecisionAudit> DecisionHistory => _decisionHistory;

    /// <summary>Independent human annotations ordered by committed revision.</summary>
    public IReadOnlyList<MailboxAssociationAnnotated> Annotations => _annotations;

    /// <summary>Most recent disposition, unaffected by annotations.</summary>
    public AssociationDecisionAudit? LastDecision { get; private set; }

    /// <summary>Retains the annotation without replacing decision facts.</summary>
    public void Apply(MailboxAssociationAnnotated e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _annotations.Add(e);
        _ = _associationDecisionIds.Add(e.DecisionAudit.DecisionSlotId);
    }

    private void ApplyDisposition(string associationId, long version, LifecycleState lifecycle, AssociationDecisionAudit? audit)
    {
        NoteApplied();
        PendingAssociation = null;
        IsReprocessedReceived = false;
        _ = _associationIds.Add(associationId);
        _ = _associationDecisionIds.Add(audit?.DecisionSlotId ?? associationId);
        LastAssociationDecisionSourceVersion = version;
        AssociationLifecycleState = lifecycle;
        LastDecision = audit;
        if (audit is not null) { _decisionHistory.Add(audit.EnvelopeId, audit); }
    }

    /// <summary>Folds the committed Confirmed disposition.</summary>
    public void Apply(MailboxEmailAssociationConfirmed e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ApplyDisposition(e.AssociationId, e.SourceVersion, LifecycleState.Associated, e.DecisionAudit);
        CurrentAssociationProjectId = e.ProjectId;
        CurrentAssociationProjectDisplayName = e.ProjectDisplayName;
    }

    /// <summary>Folds the committed Rejected disposition.</summary>
    public void Apply(MailboxEmailAssociationRejected e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ApplyDisposition(e.AssociationId, e.SourceVersion, LifecycleState.Rejected, e.DecisionAudit);
    }

    /// <summary>Folds the committed Deferred disposition.</summary>
    public void Apply(MailboxEmailAssociationDeferred e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ApplyDisposition(e.AssociationId, e.SourceVersion, LifecycleState.Deferred, e.DecisionAudit);
    }

    /// <summary>Folds the committed MarkedNeedsReview disposition.</summary>
    public void Apply(MailboxEmailAssociationMarkedNeedsReview e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ApplyDisposition(e.AssociationId, e.SourceVersion, LifecycleState.NeedsReview, e.DecisionAudit);
        if (e.DecisionAudit is { } proof)
        {
            AssociationDecisionSource = new(e.AssociationId, e.IntakeId, e.TenantId, e.SourceMailboxId,
                e.SourceConversationId, e.SourceThreadId, [], [], LifecycleState.Received, e.ConfidenceScore,
                e.ThresholdBand, e.ReasonCodes, e.ThresholdPolicyVersion, e.DerivationKernelVersion, e.DetectedAt,
                e.RedactionState, e.RetentionClass, proof.CaptureVersion, e.SchemaVersion, e.CorrelationId,
                proof.CaptureDigest, proof.CaptureVersion, proof.PolicyDigest);
        }
    }

    /// <summary>Folds the committed Resumed disposition, refreshing candidate snapshot when Story 2.8 F5 rescored.</summary>
    public void Apply(MailboxEmailAssociationResumed e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ApplyDisposition(e.AssociationId, e.SourceVersion, LifecycleState.NeedsReview, e.DecisionAudit);
        AssociationRescoredOnResume = e.RescoredOnResume;
        if (e.RescoredOnResume && AssociationDecisionSource is { } current)
        {
            AssociationDecisionSource = current with
            {
                Candidates = e.Candidates ?? [],
                Exclusions = e.Exclusions ?? [],
                ConfidenceScore = e.ConfidenceScore,
                ThresholdBand = e.ThresholdBand,
                ReasonCodes = e.ReasonCodes,
                ThresholdPolicyVersion = e.ThresholdPolicyVersion,
                DerivationKernelVersion = e.DerivationKernelVersion,
                PolicyDigest = e.RescoredPolicyDigest ?? e.DecisionAudit?.PolicyDigest ?? current.PolicyDigest,
                Thresholds = e.RescoredThresholds ?? current.Thresholds,
                RequiredEvidence = e.RescoredRequiredEvidence ?? current.RequiredEvidence,
            };
        }
    }

    /// <summary>Folds a terminal Failed association disposition while preserving capture/policy for authorized reprocessing.</summary>
    public void Apply(MailboxEmailAssociationFailed e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ApplyDisposition(e.AssociationId, e.SourceVersion, LifecycleState.Failed, e.DecisionAudit);
        LastAssociationFailureReasonCode = e.FailureReasonCode;
        LastAssociationAttemptCount = e.AttemptCount;
        AssociationRetryProfileVersion = e.RetryProfileVersion;
        if (e.DecisionAudit is { } proof)
        {
            AssociationDecisionSource = new(e.AssociationId, e.IntakeId, e.TenantId, e.SourceMailboxId,
                e.SourceConversationId, e.SourceThreadId, [], [], LifecycleState.Received, 0,
                AssociationThresholdBand.FailClosed, e.ReasonCodes, e.ThresholdPolicyVersion, e.DerivationKernelVersion, e.DetectedAt,
                e.RedactionState, e.RetentionClass, proof.CaptureVersion, e.SchemaVersion, e.CorrelationId,
                proof.CaptureDigest, proof.CaptureVersion, proof.PolicyDigest);
        }
    }

    /// <summary>Folds a new audit-linked Received association workflow created by ReprocessEmailAssociation.</summary>
    public void Apply(MailboxEmailAssociationReprocessed e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        IsReprocessedReceived = true;
        AssociationLifecycleState = LifecycleState.Received;
        LastAssociationDecisionSourceVersion = e.SourceVersion;
        PredecessorAssociationId = e.PredecessorAssociationId;
        SupersedesAssociationId = e.SupersedesAssociationId;
        AssociationRescoredOnResume = false;
        AssociationDecisionSource = new(e.AssociationId, e.IntakeId, e.TenantId, e.SourceMailboxId,
            e.SourceConversationId, e.SourceThreadId, [], [], LifecycleState.Received, 0,
            AssociationThresholdBand.FailClosed, [AssociationReasonCode.NoAuthorizedCandidate],
            e.ThresholdPolicyVersion, e.DerivationKernelVersion, e.DetectedAt,
            e.RedactionState, e.RetentionClass, e.CaptureVersion, e.SchemaVersion, e.CorrelationId,
            e.CaptureDigest, e.CaptureVersion, e.PolicyDigest);
    }

    /// <summary>Folds the committed Skipped disposition.</summary>
    public void Apply(MailboxEmailAssociationSkipped e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ApplyDisposition(e.AssociationId, e.SourceVersion, LifecycleState.Skipped, e.DecisionAudit);
        AssociationSuccessorId = e.SuccessorAssociationId ?? e.DecisionAudit?.SuccessorAssociationId;
        if (e.DecisionAudit is { } proof)
        {
            AssociationDecisionSource = new(e.AssociationId, e.IntakeId, e.TenantId, e.SourceMailboxId,
                e.SourceConversationId, e.SourceThreadId, [], [], LifecycleState.Received, e.ConfidenceScore,
                e.ThresholdBand, e.ReasonCodes, e.ThresholdPolicyVersion, e.DerivationKernelVersion, e.DetectedAt,
                e.RedactionState, e.RetentionClass, proof.CaptureVersion, e.SchemaVersion, e.CorrelationId,
                proof.CaptureDigest, proof.CaptureVersion, proof.PolicyDigest);
        }
    }

    public void Apply(MailboxEmailAssociationCorrected e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        if (_requiresCorrectionManifest && e.SourceVersion <= CorrectionPropagationSourceVersion)
        {
            return;
        }
        _ = _associationIds.Add(e.AssociationId);
        _ = _associationCorrectionIds.Add($"{e.AssociationId}:{e.CorrectionKind}:{e.SourceVersion}");
        string slotId = e.DecisionAudit?.DecisionSlotId
            ?? (e.SourceVersion > 0 ? AssociationDecisionSlot.ForRound(e.AssociationId, e.SourceVersion - 1) : e.AssociationId);
        _ = _associationDecisionIds.Add(slotId);
        LastAssociationDecisionSourceVersion = e.SourceVersion;
        AssociationLifecycleState = LifecycleState.Correcting;
        CorrectionPropagationCorrectionId = e.CorrectionId
            ?? (e.SourceVersion > 0 ? DaprCorrectionPropagationCoordinator.CorrectionIdFor(e.AssociationId, e.SourceVersion) : null);
        CorrectionPropagationSourceVersion = e.SourceVersion;
        _requiresCorrectionManifest |= e.ImpactManifest is not null || e.DecisionAudit?.ImpactManifestDigest is not null;
        CorrectionImpactManifest = e.ImpactManifest is { } manifest && manifest.Matches(e) ? manifest.Snapshot() : null;
        CorrectionIncident = null;
        _correctionAttempts.Clear();
        CorrectionPropagationWorkflowInstanceId = null;
        CorrectionPropagationStartedAtUtc = null;
        CorrectionPropagationEstimatedCompletionAtUtc = null;
        CorrectionPropagationCompletedAtUtc = null;
        CorrectionPropagationResponsibleOwnerRole = null;
        CorrectionPropagationNextSafeAction = null;
        _correctionPropagationRequiredStores.Clear();
        if (CorrectionImpactManifest is { } frozen)
        {
            _correctionPropagationRequiredStores.UnionWith(frozen.StoreKeys);
            CorrectionPropagationEstimatedCompletionAtUtc = frozen.EstimatedCompletionAtUtc;
            CorrectionPropagationResponsibleOwnerRole = DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole;
            CorrectionPropagationNextSafeAction = DaprCorrectionPropagationCoordinator.PendingNextSafeAction;
        }
        _correctionPropagationStores.Clear();
        IsCorrectionPropagationDelayed = false;
        CurrentCorrectionFingerprint = e.EvidenceRefs?.FirstOrDefault(reference =>
            reference is { EvidenceReference: "association:correction", EvidenceKind: "association-correction" })?.EvidenceFingerprint;
        PriorAssociationProjectId = e.PriorProjectId;
        CurrentAssociationProjectId = e.CorrectedProjectId;
        CurrentAssociationProjectDisplayName = e.CorrectedProjectDisplayName;
        PredecessorAssociationId = e.PredecessorAssociationId;
        SupersedesAssociationId = e.SupersedesAssociationId;
        if (e.DecisionAudit is { } audit)
        {
            LastDecision = audit;
            if (!_decisionHistory.ContainsKey(audit.EnvelopeId))
            {
                _decisionHistory.Add(audit.EnvelopeId, audit);
            }
        }
    }

    public void Apply(MailboxAssociationCorrectionPropagationStarted e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();

        if (CorrectionPropagationSourceVersion is > 0 &&
            (e.SourceVersion != CorrectionPropagationSourceVersion || e.CorrectionId != CorrectionPropagationCorrectionId ||
             CorrectionPropagationWorkflowInstanceId is not null))
        {
            return;
        }

        if (_requiresCorrectionManifest)
        {
            if (CorrectionImpactManifest is { } frozen &&
                MatchesCorrection(e.TenantId, e.AssociationId, e.IntakeId, e.PriorProjectId, e.CorrectedProjectId, e.CorrelationId) &&
                e.WorkflowInstanceId == frozen.WorkflowInstanceId && e.StartedAtUtc == frozen.StartedAtUtc &&
                e.EstimatedCompletionAtUtc == frozen.EstimatedCompletionAtUtc &&
                e.SchemaVersion == DaprCorrectionPropagationCoordinator.SchemaVersion &&
                e.ResponsibleOwnerRole == DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole &&
                e.NextSafeAction == DaprCorrectionPropagationCoordinator.PendingNextSafeAction &&
                e.RequiredStoreKeys is not null && frozen.StoreKeys.SequenceEqual(e.RequiredStoreKeys, StringComparer.Ordinal))
            {
                CorrectionPropagationWorkflowInstanceId = e.WorkflowInstanceId;
                CorrectionPropagationStartedAtUtc = e.StartedAtUtc;
            }
            return;
        }

        // Historical events selected stores at workflow start.
        CorrectionPropagationCorrectionId = e.CorrectionId;
        CorrectionPropagationWorkflowInstanceId = e.WorkflowInstanceId;
        CorrectionPropagationSourceVersion = e.SourceVersion;
        CorrectionPropagationStartedAtUtc = e.StartedAtUtc;
        CorrectionPropagationEstimatedCompletionAtUtc = e.EstimatedCompletionAtUtc;
        CorrectionPropagationCompletedAtUtc = null;
        IsCorrectionPropagationDelayed = false;
        CorrectionPropagationResponsibleOwnerRole = e.ResponsibleOwnerRole;
        CorrectionPropagationNextSafeAction = e.NextSafeAction;
        _correctionPropagationStores.Clear();
        _correctionPropagationRequiredStores.Clear();
        foreach (string storeKey in e.RequiredStoreKeys.Where(static key => !string.IsNullOrWhiteSpace(key)))
        {
            _ = _correctionPropagationRequiredStores.Add(storeKey);
        }

        AssociationLifecycleState = LifecycleState.Correcting;
    }

    public void Apply(MailboxAssociationCorrectionStoreInvalidated e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();

        if (!IsCurrentCorrectionPropagation(e.CorrectionId, e.WorkflowInstanceId, e.SourceVersion))
        {
            return;
        }

        if (_requiresCorrectionManifest &&
            (CorrectionImpactManifest is not { } frozen || !frozen.Accepts(e, LastAppliedSourceVersion - 1) ||
             !CanRecordAttempt(e)))
        {
            return;
        }
        _correctionAttempts.Add(e);
        _correctionPropagationStores[e.StoreKey] = new CorrectionPropagationStoreAcknowledgement(
            e.StoreKey,
            e.SourceVersion,
            e.StartedAtUtc,
            e.CompletedAtUtc,
            e.Outcome,
            e.FailureReasonCode,
            e.RedactionState,
            e.RetentionClass,
            e.SchemaVersion) { ImpactProof = e.ImpactProof };
    }

    /// <summary>Forbids stale retries, audit reuse, overwrites of completed items and silent missed deadlines.</summary>
    internal bool CanRecordAttempt(MailboxAssociationCorrectionStoreInvalidated attempt)
        => CorrectionImpactManifest is { } frozen &&
            AssociationLifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed &&
            attempt.ImpactProof is { } proof &&
            (CorrectionIncident is { } incident ? proof.ObservedAtUtc >= incident.DelayedAtUtc :
                !CorrectionPropagationSlo.IsBreached(frozen.EstimatedCompletionAtUtc, proof.ObservedAtUtc)) &&
            (!_correctionPropagationStores.TryGetValue(attempt.StoreKey, out var previous) ||
                !previous.IsSuccessful && attempt.StartedAtUtc >= previous.CompletedAtUtc) &&
            !_correctionAttempts.Any(prior => prior.ImpactProof?.AuditDigest == attempt.ImpactProof?.AuditDigest ||
                prior.StoreKey == attempt.StoreKey && prior.ImpactProof?.EvidenceDigest == attempt.ImpactProof?.EvidenceDigest);

    public void Apply(MailboxAssociationCorrectionPropagationCompleted e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();

        if (!IsCurrentCorrectionPropagation(e.CorrectionId, e.WorkflowInstanceId, e.SourceVersion))
        {
            return;
        }

        if (_requiresCorrectionManifest &&
            (!MatchesCorrection(e.TenantId, e.AssociationId, e.IntakeId, e.PriorProjectId, e.CorrectedProjectId, e.CorrelationId) ||
             AssociationLifecycleState is not (LifecycleState.Correcting or LifecycleState.CorrectionDelayed) ||
             e.DownstreamImpactStatus != CorrectionPropagationStatuses.Complete ||
             e.SchemaVersion != DaprCorrectionPropagationCoordinator.SchemaVersion ||
             _correctionAttempts.LastOrDefault()?.ImpactProof?.ExpectedRevision != LastAppliedSourceVersion - 2 ||
             e.CompletedStoreKeys is null || e.CompletedStoreKeys.Count != _correctionPropagationRequiredStores.Count ||
             !_correctionPropagationRequiredStores.SetEquals(e.CompletedStoreKeys) ||
             CorrectionPropagationCompletedStoreCount != CorrectionPropagationRequiredStoreCount ||
             _correctionAttempts.Any(ack => ack.ImpactProof!.ObservedAtUtc > e.CompletedAtUtc)))
        {
            return;
        }

        CorrectionPropagationCompletedAtUtc = e.CompletedAtUtc;
        IsCorrectionPropagationDelayed = false;
        CorrectionPropagationNextSafeAction = "none";
        AssociationLifecycleState = LifecycleState.Corrected;
    }

    public void Apply(MailboxAssociationCorrectionPropagationDelayed e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();

        if (_requiresCorrectionManifest)
        {
            if (CorrectionImpactManifest is not { } frozen || AssociationLifecycleState != LifecycleState.Correcting ||
                !MatchesCorrection(e.TenantId, e.AssociationId, e.IntakeId, e.PriorProjectId, e.CorrectedProjectId, e.CorrelationId) ||
                e.CorrectionId != frozen.CorrectionId || e.SourceVersion != frozen.SourceVersion ||
                e.WorkflowInstanceId != frozen.WorkflowInstanceId || e.IncidentId != frozen.IncidentId || e.Severity != "P2" ||
                e.SchemaVersion != DaprCorrectionPropagationCoordinator.SchemaVersion ||
                e.ResponsibleOwnerRole != DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole ||
                e.NextSafeAction != DaprCorrectionPropagationCoordinator.DelayedNextSafeAction ||
                !CorrectionImpactProof.ValidReason(e.ReasonCode) || e.DelayedAtUtc.Offset != TimeSpan.Zero ||
                !AssociationDecisionAudit.Digest(e.AuditDigest) ||
                e.AuditDigest != CorrectionImpactProof.DelayAuditDigest(
                    frozen.TenantId, frozen.AssociationId, frozen.CorrectionId, frozen.IncidentId,
                    e.ReasonCode, frozen.CorrelationId, e.DelayedAtUtc) ||
                !CorrectionPropagationSlo.IsBreached(frozen.EstimatedCompletionAtUtc, e.DelayedAtUtc))
            {
                return;
            }
        }
        else if (!IsCurrentCorrectionPropagation(e.CorrectionId, e.WorkflowInstanceId, e.SourceVersion))
        {
            return;
        }

        CorrectionIncident = e;
        IsCorrectionPropagationDelayed = true;
        CorrectionPropagationResponsibleOwnerRole = e.ResponsibleOwnerRole;
        CorrectionPropagationNextSafeAction = e.NextSafeAction;
        AssociationLifecycleState = LifecycleState.CorrectionDelayed;
    }

    public void Apply(AssociationConfidenceThresholdsChanged e)
    {
        ArgumentNullException.ThrowIfNull(e);
        NoteApplied();
        _ = _thresholdPolicyVersions.Add(e.PolicyVersion);
        _associationTHigh = e.THigh;
        _associationTLow = e.TLow;
        _associationThresholdPolicyVersion = e.PolicyVersion;
    }

    private bool MatchesCorrection(string tenant, string association, string intake, string prior, string target, string correlation)
        => CorrectionImpactManifest is { } frozen && frozen.TenantId == tenant && frozen.AssociationId == association &&
            frozen.IntakeId == intake && frozen.PriorProjectId == prior && frozen.CorrectedProjectId == target &&
            frozen.CorrelationId == correlation;

    private bool IsCurrentCorrectionPropagation(string correctionId, string workflowInstanceId, long sourceVersion)
        => sourceVersion == CorrectionPropagationSourceVersion &&
            string.Equals(correctionId, CorrectionPropagationCorrectionId, StringComparison.Ordinal) &&
            string.Equals(workflowInstanceId, CorrectionPropagationWorkflowInstanceId, StringComparison.Ordinal);

    private void UpsertTaskIntent(TaskIntentRecord record)
    {
        if (!_taskIntents.TryGetValue(record.TaskIntentId, out TaskIntentRecord? existing) ||
            ShouldReplaceTaskIntent(existing, record))
        {
            _taskIntents[record.TaskIntentId] = record;
        }
    }

    private static bool ShouldReplaceTaskIntent(TaskIntentRecord existing, TaskIntentRecord incoming)
        => incoming.SourceVersion > existing.SourceVersion ||
            incoming.SourceVersion == existing.SourceVersion &&
            TaskIntentStateRank(incoming.State) >= TaskIntentStateRank(existing.State);

    private static int TaskIntentStateRank(TaskIntentState state)
        => state switch
        {
            TaskIntentState.Captured => 0,
            TaskIntentState.Blocked or TaskIntentState.Rejected => 1,
            TaskIntentState.Converted or
                TaskIntentState.NotActionable or
                TaskIntentState.Duplicate or
                TaskIntentState.AlreadyHandled or
                TaskIntentState.OutOfScope => 2,
            _ => 0,
        };
}
