namespace Hexalith.ChatBot.UI.State.ProjectConversation;

/// <summary>
/// UI model for AI summary and AI outcome provenance, completion posture, and immutable source fragments.
/// </summary>
/// <param name="GeneratedBy">Safe model/provider+version token or <c>unavailable</c> when restricted.</param>
/// <param name="GeneratedAtUtc">UTC generation timestamp.</param>
/// <param name="SourceEvidenceIds">Authorized source evidence identifiers only.</param>
/// <param name="ContextPackageId">Authorized AI context package identifier when permitted.</param>
/// <param name="ContextPackageVersion">Authorized AI context package version when permitted.</param>
/// <param name="RedactionState">Applied provenance redaction state token.</param>
public sealed record ProjectConversationAiSummaryProvenanceModel(
    string GeneratedBy,
    DateTimeOffset? GeneratedAtUtc,
    IReadOnlyList<string> SourceEvidenceIds,
    string? ContextPackageId,
    string? ContextPackageVersion,
    string RedactionState)
{
    /// <summary>Gets the authorized provider identifier when model detail authority permits.</summary>
    public string? ProviderIdentifier { get; init; }

    /// <summary>Gets the authorized model identifier when model detail authority permits.</summary>
    public string? ModelIdentifier { get; init; }

    /// <summary>Gets the authorized model version when model detail authority permits.</summary>
    public string? ModelVersion { get; init; }

    /// <summary>Gets the immutable origin, trust, boundary, version, and freshness records for permitted source fragments.</summary>
    public IReadOnlyList<ProjectConversationAiSourceFragmentModel> SourceFragments { get; init; } = [];

    /// <summary>Gets the policy version or snapshot identifier bound to this AI entry.</summary>
    public string? PolicyVersion { get; init; }

    /// <summary>Gets the redaction contract version applied to this AI entry.</summary>
    public string? RedactionVersion { get; init; }

    /// <summary>Gets the retention policy version applied to this AI entry.</summary>
    public string? RetentionVersion { get; init; }

    /// <summary>Gets the canonical wire token for completion and availability state.</summary>
    public string? CompletionState { get; init; }

    /// <summary>Gets the canonical wire token distinguishing verified live invocation, A5-blocked posture, or conformance fixture.</summary>
    public string? InvocationOrigin { get; init; }

    /// <summary>Gets the explicit FR22 AI-outcome category wire token.</summary>
    public string? OutcomeCategory { get; init; }

    /// <summary>Gets the safe authority posture token.</summary>
    public string? AuthorityStatus { get; init; }

    /// <summary>Gets the safe catalog reason code.</summary>
    public string? SafeReasonCode { get; init; }

    /// <summary>Gets sanitized permitted summary text when authorized and not withheld; otherwise <see langword="null"/>.</summary>
    public string? SummaryText { get; init; }

    /// <summary>Gets the BCP-47 language tag (<c>en</c> or <c>fr</c>) for language-of-parts rendering.</summary>
    public string? SummaryLanguage { get; init; }

    /// <summary>Gets whether generated output is a committed Project message (always <see langword="false"/> for summaries/partials).</summary>
    public bool IsCommittedProjectMessage { get; init; }

    /// <summary>Gets whether the summary replaces unavailable source authority (always <see langword="false"/>).</summary>
    public bool ReplacesSourceAuthority { get; init; }

    /// <summary>Gets the safe remediation action token when untrusted instructions require a new linked request.</summary>
    public string? RemediationAction { get; init; }
}
