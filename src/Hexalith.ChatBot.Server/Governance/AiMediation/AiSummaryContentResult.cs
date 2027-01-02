using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Result returned by <see cref="IAiSummaryContentSource"/> carrying optional authorized summary text,
/// source-dependency metadata, and field-level authorization suppression decisions.
/// </summary>
/// <param name="Available">Whether permitted summary text is available for this authorized viewer.</param>
/// <param name="SummaryText">Sanitized permitted summary text when available, else <see langword="null"/>.</param>
/// <param name="SummaryLanguage">Optional BCP-47 language tag (<c>en</c> or <c>fr</c>) for language-of-parts rendering.</param>
/// <param name="DependentSourceIds">Source evidence IDs whose safe interpretation is required for <see cref="SummaryText"/>.</param>
/// <param name="SuppressedSourceIds">Source evidence IDs the viewer lacks authority to view.</param>
/// <param name="MissingSourceIds">Required source evidence IDs that are currently missing or unavailable.</param>
/// <param name="AllowModelDetail">Whether model/provider details may be exposed to this viewer.</param>
/// <param name="AllowGeneratedContent">Whether generated summary fields may be exposed to this viewer.</param>
/// <param name="CompletionStateOverride">Optional explicit completion state override (e.g. partial, failed, missing-source).</param>
/// <param name="InvocationOriginOverride">Optional explicit invocation origin (e.g. conformance-fixture or a5-blocked).</param>
/// <param name="RedactionState">Applied redaction state token.</param>
internal sealed record AiSummaryContentResult(
    bool Available,
    string? SummaryText = null,
    string? SummaryLanguage = null,
    IReadOnlyList<string>? DependentSourceIds = null,
    IReadOnlyList<string>? SuppressedSourceIds = null,
    IReadOnlyList<string>? MissingSourceIds = null,
    bool AllowModelDetail = true,
    bool AllowGeneratedContent = true,
    AiSummaryCompletionState? CompletionStateOverride = null,
    AiInvocationOrigin? InvocationOriginOverride = null,
    string RedactionState = "metadata_only");
