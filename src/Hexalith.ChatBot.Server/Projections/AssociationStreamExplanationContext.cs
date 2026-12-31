using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>
/// Canonical stream explanation context read directly from immutable EventStore events without mutating read models.
/// </summary>
/// <param name="ActiveHighThreshold">Active auto-association high threshold (<c>T_high</c>) recorded in the stream, when present.</param>
/// <param name="RequiredEvidenceClasses">Required deterministic evidence classes recorded at scoring time, when present.</param>
/// <param name="OriginalDecisionSummary">Immutable original association decision summary when superseded by a later human decision or correction.</param>
/// <param name="LatestRationaleText">Normalized rationale text from the latest human decision or correction event, if present and valid.</param>
/// <param name="LatestRationaleRedactionState">Redaction posture of the latest rationale event.</param>
/// <param name="LatestRationaleProjectIds">Project identifiers whose authorization governs disclosure of <paramref name="LatestRationaleText"/>.</param>
internal sealed record AssociationStreamExplanationContext(
    double? ActiveHighThreshold,
    IReadOnlyList<AssociationSignalClass>? RequiredEvidenceClasses,
    AssociationDecisionSummary? OriginalDecisionSummary,
    string? LatestRationaleText,
    string? LatestRationaleRedactionState,
    IReadOnlySet<string> LatestRationaleProjectIds)
{
    /// <summary>Read-only notes bound to the exact decision and governing Projects.</summary>
    internal IReadOnlyList<(ProjectConversationReviewHistoryEntry Entry, string[] Projects)> Notes { get; init; } = [];
}
