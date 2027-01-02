using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed record AiOutcomeEventView(
    string TenantId,
    string ProjectId,
    AiOutcomeKind OutcomeKind,
    AiOutcomeStatus OutcomeStatus,
    DateTimeOffset OccurredAtUtc,
    long SourceVersion,
    string CorrelationId,
    string ActorId,
    string ActorType,
    string? ProposalId = null,
    string? RequestId = null,
    string? RequesterId = null,
    string? SourceConversationItemId = null,
    string? SourceMessageId = null,
    string? OperationId = null,
    AiActionRiskClass? RiskClass = null,
    IReadOnlyList<string>? RiskActionClasses = null,
    string? PolicyReasonCode = null,
    string? ClassifierVersion = null,
    string? RiskInputTuple = null,
    string? RequesterAuthorityClass = null,
    string? IndeterminateReason = null,
    string? PolicySnapshotId = null,
    string? PolicySnapshotVisibility = null,
    string? ContextPackageId = null,
    string? ContextPackageVersion = null,
    string? ContextRedactionState = null,
    IReadOnlyList<string>? AuthorizedContextReferences = null,
    IReadOnlyList<string>? ExcludedContextReasons = null,
    string? GeneratedSummaryRedactionState = null,
    string? GeneratedContentVisibility = null,
    string? CommandName = null,
    string? CommandAllowlistVersion = null,
    string? ApprovalId = null,
    string? ApprovalStatus = null,
    string? ExecutionStatus = null,
    string? ExecutionOutcomeCode = null,
    string? AuditOperationId = null,
    string? AuditStatus = null,
    string? FailureCode = null,
    string? Retryability = null,
    string? SafeNextAction = null,
    string? SupersedesAiOutcomeId = null,
    string? SupersededByAiOutcomeId = null,
    long? AiResponseSequence = null,
    string? AiResponseProgressState = null,
    string? AiResponseTerminalReason = null,
    string? AiResponseVisibilityState = null,
    bool? AiResponseIsTerminal = null,
    string RedactionState = ChatBotDetailVisibility.MetadataOnly,
    string RetentionClass = "collaboration_input")
{
    /// <summary>Gets the safe model/provider identifier token.</summary>
    public string? ProviderIdentifier { get; init; }

    /// <summary>Gets the safe model identifier token.</summary>
    public string? ModelIdentifier { get; init; }

    /// <summary>Gets the safe model version token.</summary>
    public string? ModelVersion { get; init; }

    /// <summary>Gets the UTC timestamp when the AI summary or outcome was generated.</summary>
    public DateTimeOffset? GeneratedAtUtc { get; init; }

    /// <summary>Gets the immutable origin, trust, and boundary records for referenced source fragments.</summary>
    public IReadOnlyList<ProjectConversationAiSourceFragment>? SourceFragments { get; init; }

    /// <summary>Gets the policy version bound to this AI entry.</summary>
    public string? PolicyVersion { get; init; }

    /// <summary>Gets the redaction contract version applied to this AI entry.</summary>
    public string? RedactionVersion { get; init; }

    /// <summary>Gets the retention policy version applied to this AI entry.</summary>
    public string? RetentionVersion { get; init; }

    /// <summary>Gets the explicit completion state of the AI summary or outcome.</summary>
    public AiSummaryCompletionState? CompletionState { get; init; }

    /// <summary>Gets whether this record came from a verified live invocation, an A5-blocked path, or a conformance fixture.</summary>
    public AiInvocationOrigin? InvocationOrigin { get; init; }

    /// <summary>Gets the explicit FR22 AI-outcome category.</summary>
    public AiOutcomeCategory? OutcomeCategory { get; init; }

    /// <summary>Gets the safe authority posture token.</summary>
    public string? AuthorityStatus { get; init; }

    /// <summary>Gets the visibility state for model/provider details.</summary>
    public string? ModelDetailVisibility { get; init; }

    /// <summary>Gets the optional BCP-47 language tag for generated summary prose.</summary>
    public string? SummaryLanguage { get; init; }

    /// <summary>Gets the originating surface or worker token.</summary>
    public string? SurfaceOrigin { get; init; }

    /// <summary>Gets the safe remediation action token.</summary>
    public string? RemediationAction { get; init; }

    public string StableItemId => ProjectConversationItemView.AiOutcomeItemIdFor(
        StableIdentity,
        OutcomeKind,
        SourceVersion);

    private string StableIdentity => ProposalId ?? OperationId ?? RequestId ?? throw new InvalidOperationException("AI outcome identity is required.");
}
