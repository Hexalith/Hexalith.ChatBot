namespace Hexalith.ChatBot.UI.State.ProjectConversation;

/// <summary>
/// UI projection of a conversation item's message classification and independently versioned TaskIntentDetector evaluation.
/// </summary>
/// <param name="Kind">Coarse <c>informational</c> versus <c>actionable</c> grouping.</param>
/// <param name="KernelVersion">Deterministic classification kernel or detector version.</param>
/// <param name="ConfidenceScore">Finite confidence score in [0.0, 1.0].</param>
/// <param name="MessageCode">Stable safe message/catalog code explaining the classification outcome.</param>
/// <param name="SourceEvidenceIds">Safe metadata evidence identifiers.</param>
/// <param name="RedactionState">Effective redaction state for classification evidence.</param>
public sealed record ProjectConversationItemClassificationModel(
    string Kind,
    string KernelVersion,
    double ConfidenceScore,
    string MessageCode,
    IReadOnlyList<string> SourceEvidenceIds,
    string RedactionState)
{
    /// <summary>Gets the closed categorical label (<c>informational</c>, <c>request-information</c>, <c>request-action</c>, or <c>request-decision</c>).</summary>
    public string? IntentCategory { get; init; }

    /// <summary>Gets the typed evaluation outcome state (<c>classified</c>, <c>low-confidence</c>, <c>conflicting-evidence</c>, etc.).</summary>
    public string? EvaluationState { get; init; }

    /// <summary>Gets the independently versioned TaskIntentDetector runtime version.</summary>
    public string? DetectorVersion { get; init; }

    /// <summary>Gets the independent runtime artifact identifier for TaskIntentDetector.</summary>
    public string? DetectorArtifactId { get; init; }

    /// <summary>Gets the UTC evaluation timestamp recorded by TaskIntentDetector.</summary>
    public DateTimeOffset? EvaluatedAtUtc { get; init; }

    /// <summary>Gets the immutable source message identifier when permitted to the viewer.</summary>
    public string? SourceMessageId { get; init; }

    /// <summary>Gets the exact immutable source message version evaluated.</summary>
    public long? SourceMessageVersion { get; init; }

    /// <summary>Gets the immutable evidence version associated with the intent marker.</summary>
    public long? EvidenceVersion { get; init; }

    /// <summary>Gets the source provenance recorded on the projected intent marker.</summary>
    public string? SourceProvenance { get; init; }

    /// <summary>Gets the retention class recorded on the projected intent marker.</summary>
    public string? RetentionClass { get; init; }

    /// <summary>Gets the correlation identifier recorded on the projected intent marker.</summary>
    public string? CorrelationId { get; init; }

    /// <summary>Gets the validated evidence offsets and optional permitted excerpts.</summary>
    public IReadOnlyList<ProjectConversationIntentEvidenceModel> EvidenceOffsets { get; init; } = [];

    /// <summary>Gets the safe read-only guidance code for later governed disposition.</summary>
    public string? SafeGuidanceCode { get; init; }
}
