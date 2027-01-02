using System.Text.Json.Serialization;

namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>
/// Metadata-only, project-scoped AI context manifest derived from authorized attachment projections.
/// </summary>
public sealed record ProjectAiContextPackage(
    string TenantId,
    string ProjectId,
    string PolicySnapshotId,
    string RedactionDecision,
    string RetentionClass,
    string ProviderReuseSetting,
    string PackageId,
    string PackageVersion,
    string SchemaVersion,
    long SourceVersion,
    string CorrelationId,
    IReadOnlyList<ProjectAiContextPackageFile> IncludedFiles,
    IReadOnlyList<ProjectAiContextPackageExclusion> ExcludedFiles,
    IReadOnlyList<string> SourceEvidenceReferences,
    string SourceProvenance,
    string DerivationKernelVersion)
{
    public const string SchemaVersionValue = "chatbot.project-ai-context-package.v1";
    public const string DerivationKernelVersionValue = "chatbot.project-ai-context-package.kernel.v1";

    /// <summary>Gets the immutable origin, trust, and instruction-versus-data boundary records for context fragments.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ProjectConversationAiSourceFragment>? ContextFragments { get; init; }

    /// <summary>Gets whether untrusted instruction-like content was detected and blocked before model or tool invocation.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? UntrustedInstructionDetected { get; init; }

    /// <summary>Gets the safe refusal reason code when packaging fails closed (for example, <c>untrusted-instruction-detected</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RefusalReasonCode { get; init; }

    /// <summary>Gets the safe remediation guidance token requiring exclusion/quarantine and a new linked request.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RemediationRequired { get; init; }

    /// <summary>Gets the safe metadata-only references of fragments excluded or quarantined due to untrusted instructions.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? QuarantinedFragmentReferences { get; init; }
}
