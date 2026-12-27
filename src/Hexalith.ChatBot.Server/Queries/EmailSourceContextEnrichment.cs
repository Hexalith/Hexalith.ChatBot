using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Queries;

/// <summary>
/// Post-authorization, sanitized email source content and freshness enrichment applied when building
/// a <see cref="Contracts.Queries.ProjectConversationItem"/> response.
/// </summary>
internal sealed record EmailSourceContextEnrichment(
    EmailSourceContentState ContentState,
    SourceEvidenceFreshness Freshness,
    DateTimeOffset ObservedAtUtc,
    string? SenderDisplay = null,
    IReadOnlyList<string>? Recipients = null,
    string? SubjectContext = null,
    string? BodyContext = null,
    string? ContentMediaType = null,
    bool SuppressSensitiveMetadata = false);
