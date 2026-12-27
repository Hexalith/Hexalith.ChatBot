using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.AiMediation;

internal sealed record MailboxMessageContentResult(
    bool Available,
    string ReasonCode,
    string? Content = null,
    string ContentType = "text/plain",
    string RedactionState = "metadata_only")
{
    /// <summary>Gets the explicit visibility or redaction state for associated email context rendering.</summary>
    public EmailSourceContentState? ContentState { get; init; }

    /// <summary>Gets the permitted email subject text prior to conversation sanitization.</summary>
    public string? Subject { get; init; }

    /// <summary>Gets the permitted sender display or origin label prior to conversation sanitization.</summary>
    public string? SenderDisplay { get; init; }

    /// <summary>Gets the permitted recipient display entries prior to conversation sanitization.</summary>
    public IReadOnlyList<string>? AuthorizedRecipients { get; init; }

    /// <summary>Gets the authoritative freshness state for this source evidence reference.</summary>
    public SourceEvidenceFreshness? Freshness { get; init; }

    /// <summary>Gets the UTC observation timestamp associated with <see cref="Freshness"/>.</summary>
    public DateTimeOffset? ObservedAtUtc { get; init; }
}
