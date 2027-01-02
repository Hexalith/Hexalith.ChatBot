using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Queries;

/// <summary>
/// Query-time authorized AI summary provenance and field-level redaction enrichment for an AI outcome item.
/// Computed after authorization and before response assembly so unauthorized sources, model details, or
/// generated content never enter the response payload.
/// </summary>
/// <param name="GeneratedBy">Safe display token (<c>provider/model+version</c>) or <c>unavailable</c> when model details are restricted.</param>
/// <param name="ProviderIdentifier">Authorized provider identifier or <see langword="null"/> when restricted.</param>
/// <param name="ModelIdentifier">Authorized model identifier or <see langword="null"/> when restricted.</param>
/// <param name="ModelVersion">Authorized model version or <see langword="null"/> when restricted.</param>
/// <param name="GeneratedAtUtc">UTC generation timestamp.</param>
/// <param name="SourceEvidenceIds">Permitted source evidence IDs only; suppressed sources are omitted without counts or placeholders.</param>
/// <param name="SourceFragments">Immutable permitted source fragments carrying origin, trust, boundary, version, and freshness.</param>
/// <param name="ContextPackageId">Authorized context package ID or <see langword="null"/> when restricted.</param>
/// <param name="ContextPackageVersion">Authorized context package version or <see langword="null"/> when restricted.</param>
/// <param name="PolicyVersion">Policy version or snapshot reference bound to this entry.</param>
/// <param name="RedactionVersion">Redaction contract version applied to this entry.</param>
/// <param name="RetentionVersion">Retention class or policy version applied to this entry.</param>
/// <param name="CompletionState">Explicit completion and availability posture.</param>
/// <param name="InvocationOrigin">Verified invocation posture (never <see cref="AiInvocationOrigin.LiveProduction"/> unless A5 is approved-current).</param>
/// <param name="OutcomeCategory">Explicit FR22 AI-outcome category.</param>
/// <param name="AuthorityStatus">Safe authority posture token.</param>
/// <param name="SafeReasonCode">Safe catalog reason code.</param>
/// <param name="RedactionState">Applied provenance redaction state (<c>metadata_only</c>, <c>redacted</c>, or <c>unavailable</c>).</param>
/// <param name="SummaryText">Sanitized permitted summary text when authorized and not dependent on suppressed sources; otherwise <see langword="null"/>.</param>
/// <param name="SummaryLanguage">BCP-47 language tag for <see cref="SummaryText"/> when present.</param>
/// <param name="IsCommittedProjectMessage">Always <see langword="false"/> for partial or summary content.</param>
/// <param name="ReplacesSourceAuthority">Always <see langword="false"/>.</param>
/// <param name="RemediationAction">Optional safe remediation token.</param>
/// <param name="SuppressedSourceIds">Internal set of unauthorized source IDs to strip from sibling item references before serialization.</param>
/// <param name="WithholdGeneratedFields">Whether generated visibility/redaction fields on the enclosing item must be clamped to <c>redacted</c>.</param>
internal sealed record AiSummaryReadEnrichment(
    string GeneratedBy,
    string? ProviderIdentifier,
    string? ModelIdentifier,
    string? ModelVersion,
    DateTimeOffset? GeneratedAtUtc,
    IReadOnlyList<string> SourceEvidenceIds,
    IReadOnlyList<ProjectConversationAiSourceFragment> SourceFragments,
    string? ContextPackageId,
    string? ContextPackageVersion,
    string? PolicyVersion,
    string? RedactionVersion,
    string? RetentionVersion,
    AiSummaryCompletionState CompletionState,
    AiInvocationOrigin InvocationOrigin,
    AiOutcomeCategory OutcomeCategory,
    string AuthorityStatus,
    string? SafeReasonCode,
    string RedactionState,
    string? SummaryText,
    string? SummaryLanguage,
    bool IsCommittedProjectMessage,
    bool ReplacesSourceAuthority,
    string? RemediationAction,
    IReadOnlySet<string> SuppressedSourceIds,
    bool WithholdGeneratedFields);
