using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>
/// Projected and detector-evaluated message classification metadata for a project conversation item.
/// </summary>
/// <param name="Kind">Coarse informational versus actionable grouping.</param>
/// <param name="KernelVersion">Deterministic classification kernel or detector version.</param>
/// <param name="ConfidenceScore">Finite confidence score in [0.0, 1.0].</param>
/// <param name="MessageCode">Stable safe message/catalog code explaining the classification outcome.</param>
/// <param name="SourceEvidenceIds">Safe metadata evidence identifiers.</param>
/// <param name="RedactionState">Effective redaction state for classification evidence.</param>
public sealed record ProjectConversationItemClassification(
    ProjectConversationClassificationKind Kind,
    string KernelVersion,
    double ConfidenceScore,
    string MessageCode,
    IReadOnlyList<string> SourceEvidenceIds,
    string RedactionState)
{
    /// <summary>Gets the closed categorical label emitted by TaskIntentDetector when determinate.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TaskIntentCategory? IntentCategory { get; init; }

    /// <summary>Gets the typed evaluation state distinguishing determinate classification from indeterminate or safe failure states.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TaskIntentEvaluationState? EvaluationState { get; init; }

    /// <summary>Gets the independently versioned TaskIntentDetector runtime version.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DetectorVersion { get; init; }

    /// <summary>Gets the independent runtime artifact identifier for TaskIntentDetector.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DetectorArtifactId { get; init; }

    /// <summary>Gets the UTC evaluation timestamp recorded by TaskIntentDetector.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? EvaluatedAtUtc { get; init; }

    /// <summary>Gets the immutable source message identifier when permitted to the viewer.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceMessageId { get; init; }

    /// <summary>Gets the exact immutable source message version evaluated by TaskIntentDetector.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? SourceMessageVersion { get; init; }

    /// <summary>Gets the immutable evidence version associated with the projected intent marker.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? EvidenceVersion { get; init; }

    /// <summary>Gets the source provenance recorded on the projected intent marker.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceProvenance { get; init; }

    /// <summary>Gets the retention class recorded on the projected intent marker.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RetentionClass { get; init; }

    /// <summary>Gets the correlation identifier recorded on the projected intent marker.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CorrelationId { get; init; }

    /// <summary>Gets the validated source evidence offsets and optional permitted excerpts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ProjectConversationIntentEvidence>? EvidenceOffsets { get; init; }

    /// <summary>Gets the safe read-only guidance code for later governed disposition.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SafeGuidanceCode { get; init; }
}
