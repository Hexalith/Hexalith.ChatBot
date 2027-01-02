using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>
/// Provenance, completion posture, and source-separation metadata for an AI summary or AI outcome entry.
/// </summary>
/// <param name="GeneratedBy">Safe model/provider+version display token or <c>unavailable</c> when restricted.</param>
/// <param name="GeneratedAtUtc">UTC timestamp when the summary or outcome was generated.</param>
/// <param name="SourceEvidenceIds">Authorized source evidence identifiers referenced by this entry.</param>
/// <param name="ContextPackageId">Authorized AI context package identifier when permitted.</param>
/// <param name="ContextPackageVersion">Authorized AI context package version when permitted.</param>
/// <param name="RedactionState">Applied redaction state (<c>metadata_only</c>, <c>redacted</c>, or <c>unavailable</c>).</param>
public sealed record ProjectConversationAiSummaryProvenance(
    string GeneratedBy,
    DateTimeOffset? GeneratedAtUtc,
    IReadOnlyList<string> SourceEvidenceIds,
    string? ContextPackageId,
    string? ContextPackageVersion,
    string RedactionState)
{
    /// <summary>Gets the authorized safe provider identifier token, omitted when model details are restricted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProviderIdentifier { get; init; }

    /// <summary>Gets the authorized safe model identifier token, omitted when model details are restricted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ModelIdentifier { get; init; }

    /// <summary>Gets the authorized safe model version token, omitted when model details are restricted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ModelVersion { get; init; }

    /// <summary>Gets the immutable origin, trust, boundary, version, and freshness provenance for each permitted source fragment.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ProjectConversationAiSourceFragment>? SourceFragments { get; init; }

    /// <summary>Gets the policy version or snapshot identifier bound to this AI entry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PolicyVersion { get; init; }

    /// <summary>Gets the redaction contract version applied to this AI entry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RedactionVersion { get; init; }

    /// <summary>Gets the retention policy or class version applied to this AI entry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RetentionVersion { get; init; }

    /// <summary>Gets the explicit completion and availability condition of generated content.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AiSummaryCompletionState? CompletionState { get; init; }

    /// <summary>Gets whether this entry reflects a verified live invocation, an A5-blocked posture, or a conformance fixture.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AiInvocationOrigin? InvocationOrigin { get; init; }

    /// <summary>Gets the explicit FR22 AI-outcome category for independent rendering and testing.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AiOutcomeCategory? OutcomeCategory { get; init; }

    /// <summary>Gets the safe authority posture token describing approval or actor authority status.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AuthorityStatus { get; init; }

    /// <summary>Gets the safe catalog reason code explaining denial, failure, containment, or degraded state.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SafeReasonCode { get; init; }

    /// <summary>Gets sanitized permitted summary text when authorized and not withheld; otherwise <see langword="null"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SummaryText { get; init; }

    /// <summary>Gets the BCP-47 language tag (<c>en</c> or <c>fr</c>) for language-of-parts rendering of <see cref="SummaryText"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SummaryLanguage { get; init; }

    /// <summary>Gets whether generated output is a committed Project message (always <see langword="false"/> for partial or summary output).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsCommittedProjectMessage { get; init; }

    /// <summary>Gets whether the summary replaces unavailable source authority (always <see langword="false"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ReplacesSourceAuthority { get; init; }

    /// <summary>Gets the safe remediation action token when untrusted instructions or stale context require a new linked request.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RemediationAction { get; init; }
}
