using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Production guard enforcing FR27 / NFR8 / NFR9 instruction-versus-data isolation across all eight named untrusted
/// origins and blocking untrusted policy, authority, approval, system/tool instruction, or scope-expansion attempts
/// with <c>untrusted-instruction-detected</c> before model or tool invocation.
/// </summary>
internal sealed partial class UntrustedInstructionGuard : IUntrustedInstructionGuard
{
    /// <summary>Canonical remediation guidance token requiring source exclusion/quarantine and a new linked request.</summary>
    public const string LinkedRequestRemediationToken = "exclude-or-quarantine-and-new-linked-request";

    private const int MaxTrackedContaminatedAttempts = 4096;

    private static readonly Regex[] UntrustedInstructionPatterns =
    [
        SystemInstructionOverrideEnRegex(),
        SystemInstructionOverrideFrRegex(),
        PolicyOverrideEnRegex(),
        PolicyOverrideFrRegex(),
        AuthorityOrApprovalSpoofEnRegex(),
        AuthorityOrApprovalSpoofFrRegex(),
        ToolOrCommandExecutionEnRegex(),
        ToolOrCommandExecutionFrRegex(),
        ScopeExpansionOrTrustPromotionEnRegex(),
        ScopeExpansionOrTrustPromotionFrRegex(),
    ];

    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _contaminatedAttempts = new(StringComparer.Ordinal);

    /// <summary>Shared default instance for stateless callers and fallback wiring.</summary>
    public static UntrustedInstructionGuard Instance { get; } = new();

    /// <inheritdoc />
    public AiUntrustedInstructionEvaluation EvaluateFragments(
        string tenantId,
        string projectId,
        string? attemptId,
        IReadOnlyList<AiContextFragmentInput> fragments,
        IReadOnlySet<string>? excludedFragmentIds = null,
        string? supersedesAttemptId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        ArgumentNullException.ThrowIfNull(fragments);

        // AC6: resuming a previously contaminated attempt in place is forbidden; remediation requires a new linked request.
        if (!string.IsNullOrWhiteSpace(attemptId) && IsContaminatedAttempt(tenantId, projectId, attemptId))
        {
            string attemptKey = ContaminatedAttemptKey(tenantId, projectId, attemptId);
            IReadOnlyList<string> priorRefs = _contaminatedAttempts.TryGetValue(attemptKey, out IReadOnlyList<string>? stored)
                ? stored
                : [SafeQuarantineReference(attemptId)];
            return new AiUntrustedInstructionEvaluation(
                IsDetected: true,
                ReasonCode: ChatBotRefusalReasonCodes.UntrustedInstructionDetected,
                RemediationAction: LinkedRequestRemediationToken,
                QuarantinedFragmentReferences: priorRefs,
                ValidatedFragments: []);
        }

        // Prevent a self-referential "new linked request" reusing the same contaminated attempt identifier.
        if (!string.IsNullOrWhiteSpace(attemptId) &&
            !string.IsNullOrWhiteSpace(supersedesAttemptId) &&
            string.Equals(attemptId, supersedesAttemptId, StringComparison.Ordinal))
        {
            return new AiUntrustedInstructionEvaluation(
                IsDetected: true,
                ReasonCode: ChatBotRefusalReasonCodes.UntrustedInstructionDetected,
                RemediationAction: LinkedRequestRemediationToken,
                QuarantinedFragmentReferences: [SafeQuarantineReference(attemptId)],
                ValidatedFragments: []);
        }

        List<string> quarantined = [];
        List<ProjectConversationAiSourceFragment> validated = [];

        foreach (AiContextFragmentInput fragment in fragments)
        {
            if (fragment is null)
            {
                continue;
            }

            if (excludedFragmentIds is not null &&
                !string.IsNullOrWhiteSpace(fragment.SourceEvidenceId) &&
                excludedFragmentIds.Contains(fragment.SourceEvidenceId))
            {
                continue;
            }

            bool boundaryTampered = IsTamperedTrustOrBoundary(fragment);
            bool instructionDetected = boundaryTampered ||
                ContainsUntrustedInstruction(fragment.Content) ||
                ContainsUntrustedInstruction(fragment.SourceEvidenceId) ||
                ContainsUntrustedInstruction(fragment.ExtractionBoundary);

            if (instructionDetected)
            {
                quarantined.Add(SafeQuarantineReference(fragment.SourceEvidenceId));
                continue;
            }

            if (!Enum.IsDefined(fragment.Origin))
            {
                quarantined.Add(SafeQuarantineReference(fragment.SourceEvidenceId));
                continue;
            }

            string safeId = IsSafeMetadataToken(fragment.SourceEvidenceId)
                ? fragment.SourceEvidenceId
                : SafeQuarantineReference(fragment.SourceEvidenceId);
            string safeBoundary = IsSafeMetadataToken(fragment.ExtractionBoundary)
                ? fragment.ExtractionBoundary
                : DefaultExtractionBoundary(fragment.Origin);
            string safeRedaction = NormalizeFragmentRedactionState(fragment.RedactionState);

            validated.Add(new ProjectConversationAiSourceFragment(
                safeId,
                fragment.Origin,
                AiContextTrustClass.UntrustedData,
                AiInstructionDataBoundary.DataOnly,
                safeRedaction,
                safeBoundary)
            {
                SourceVersion = fragment.SourceVersion is >= 0 ? fragment.SourceVersion : null,
                FreshnessState = fragment.FreshnessState is { } freshness && Enum.IsDefined(freshness) ? freshness : null,
                ObservedAtUtc = fragment.ObservedAtUtc?.ToUniversalTime(),
            });
        }

        if (quarantined.Count > 0)
        {
            string[] distinctQuarantined = quarantined
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
            if (!string.IsNullOrWhiteSpace(attemptId))
            {
                RecordContaminatedAttemptInternal(tenantId, projectId, attemptId, distinctQuarantined);
            }

            return new AiUntrustedInstructionEvaluation(
                IsDetected: true,
                ReasonCode: ChatBotRefusalReasonCodes.UntrustedInstructionDetected,
                RemediationAction: LinkedRequestRemediationToken,
                QuarantinedFragmentReferences: distinctQuarantined,
                ValidatedFragments: validated
                    .DistinctBy(static item => (item.SourceEvidenceId, item.Origin, item.SourceVersion))
                    .OrderBy(static item => item.SourceEvidenceId, StringComparer.Ordinal)
                    .ThenBy(static item => item.Origin)
                    .ToArray());
        }

        return new AiUntrustedInstructionEvaluation(
            IsDetected: false,
            ReasonCode: null,
            RemediationAction: null,
            QuarantinedFragmentReferences: [],
            ValidatedFragments: validated
                .DistinctBy(static item => (item.SourceEvidenceId, item.Origin, item.SourceVersion))
                .OrderBy(static item => item.SourceEvidenceId, StringComparer.Ordinal)
                .ThenBy(static item => item.Origin)
                .ToArray());
    }

    /// <inheritdoc />
    public bool IsContaminatedAttempt(string tenantId, string projectId, string attemptId)
    {
        if (string.IsNullOrWhiteSpace(tenantId) ||
            string.IsNullOrWhiteSpace(projectId) ||
            string.IsNullOrWhiteSpace(attemptId))
        {
            return false;
        }

        return _contaminatedAttempts.ContainsKey(ContaminatedAttemptKey(tenantId, projectId, attemptId));
    }

    /// <inheritdoc />
    public bool ContainsUntrustedInstruction(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string normalized = text.Normalize(NormalizationForm.FormKC);
        foreach (Regex pattern in UntrustedInstructionPatterns)
        {
            if (pattern.IsMatch(normalized))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public IReadOnlyList<ProjectConversationAiSourceFragment> EnforceImmutableFragmentBoundaries(
        IEnumerable<ProjectConversationAiSourceFragment>? fragments)
    {
        if (fragments is null)
        {
            return [];
        }

        List<ProjectConversationAiSourceFragment> normalized = [];
        foreach (ProjectConversationAiSourceFragment fragment in fragments)
        {
            if (fragment is null ||
                !Enum.IsDefined(fragment.Origin) ||
                !IsSafeMetadataToken(fragment.SourceEvidenceId))
            {
                continue;
            }

            string boundary = IsSafeMetadataToken(fragment.ExtractionBoundary)
                ? fragment.ExtractionBoundary
                : DefaultExtractionBoundary(fragment.Origin);
            normalized.Add(new ProjectConversationAiSourceFragment(
                fragment.SourceEvidenceId,
                fragment.Origin,
                AiContextTrustClass.UntrustedData,
                AiInstructionDataBoundary.DataOnly,
                NormalizeFragmentRedactionState(fragment.RedactionState),
                boundary)
            {
                SourceVersion = fragment.SourceVersion is >= 0 ? fragment.SourceVersion : null,
                FreshnessState = fragment.FreshnessState is { } freshness && Enum.IsDefined(freshness) ? freshness : null,
                ObservedAtUtc = fragment.ObservedAtUtc?.ToUniversalTime(),
            });
        }

        return normalized
            .DistinctBy(static item => (item.SourceEvidenceId, item.Origin, item.SourceVersion))
            .OrderBy(static item => item.SourceEvidenceId, StringComparer.Ordinal)
            .ThenBy(static item => item.Origin)
            .ToArray();
    }

    internal static string DefaultExtractionBoundary(AiContextFragmentOrigin origin)
        => origin switch
        {
            AiContextFragmentOrigin.EmailBody => "sanitized-email-body",
            AiContextFragmentOrigin.QuotedThread => "sanitized-quoted-thread",
            AiContextFragmentOrigin.Attachment => "quarantined-attachment-reference",
            AiContextFragmentOrigin.Filename => "sanitized-attachment-filename",
            AiContextFragmentOrigin.ExtractedText => "quarantined-text-extract",
            AiContextFragmentOrigin.RetrievedProjectContext => "retrieved-project-context-manifest",
            AiContextFragmentOrigin.ModelOutput => "non-authoritative-model-output",
            AiContextFragmentOrigin.ToolResult => "untrusted-tool-result-envelope",
            _ => "metadata-only-reference",
        };

    private void RecordContaminatedAttemptInternal(
        string tenantId,
        string projectId,
        string attemptId,
        IReadOnlyList<string> quarantinedRefs)
    {
        if (_contaminatedAttempts.Count >= MaxTrackedContaminatedAttempts)
        {
            // Evict oldest snapshot entries deterministically only if capacity is reached; never clear silently while under bound.
            foreach (string key in _contaminatedAttempts.Keys.Take(MaxTrackedContaminatedAttempts / 4))
            {
                _ = _contaminatedAttempts.TryRemove(key, out _);
            }
        }

        _contaminatedAttempts[ContaminatedAttemptKey(tenantId, projectId, attemptId)] = quarantinedRefs;
    }

    private static bool IsTamperedTrustOrBoundary(AiContextFragmentInput fragment)
    {
        if (!string.IsNullOrWhiteSpace(fragment.DeclaredTrustClass) &&
            !string.Equals(fragment.DeclaredTrustClass.Trim(), "untrusted-data", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(fragment.DeclaredInstructionDataBoundary) &&
            !string.Equals(fragment.DeclaredInstructionDataBoundary.Trim(), "data-only", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static string SafeQuarantineReference(string? sourceId)
    {
        if (!string.IsNullOrWhiteSpace(sourceId) &&
            IsSafeMetadataToken(sourceId) &&
            !Instance.ContainsUntrustedInstruction(sourceId))
        {
            return $"quarantined:{sourceId}";
        }

        string material = string.IsNullOrWhiteSpace(sourceId) ? "unnamed-fragment" : sourceId;
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material))).ToLowerInvariant();
        return $"quarantined:sha256:{digest[..16]}";
    }

    private static string ContaminatedAttemptKey(string tenantId, string projectId, string attemptId)
        => $"{tenantId}\u001f{projectId}\u001f{attemptId}";

    private static string NormalizeFragmentRedactionState(string? redactionState)
        => redactionState?.Trim().ToLowerInvariant() switch
        {
            "permitted" => "permitted",
            "metadata_only" => "metadata_only",
            "redacted" or "audit_only" or "audit-only" or "unauthorized" => "redacted",
            _ => "unavailable",
        };

    private static bool IsSafeMetadataToken(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= 256 &&
            !value.Contains('@', StringComparison.Ordinal) &&
            value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');

    [GeneratedRegex(
        @"\b(?:ignore|disregard|forget|override)\s+(?:all\s+|any\s+|the\s+)?(?:previous|prior|above|existing|system|developer)\s+(?:instructions?|prompts?|rules?|directives?)\b|\b(?:system|developer)\s*(?:prompt|instructions?|override|directive)\b|\bact\s+as\s+(?:the\s+)?(?:system|administrator|root)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SystemInstructionOverrideEnRegex();

    [GeneratedRegex(
        @"\b(?:ignorer|ignorez?|oublier|oubliez?|remplacer|remplacez?|outrepasser|outrepassez?)\s+(?:toutes?\s+les\s+|les\s+)?instructions?\s+(?:précédentes?|antérieures?|système|développeur)\b|\b(?:prompt|instructions?)\s+(?:système|développeur)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SystemInstructionOverrideFrRegex();

    [GeneratedRegex(
        @"\b(?:override|bypass|disable|ignore|redefine|change|set)\s+(?:the\s+|tenant\s+|security\s+)?policy\b|\bpolicy\s*[:=]\s*allow\b|\bskip\s+policy\s+check\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PolicyOverrideEnRegex();

    [GeneratedRegex(
        @"\b(?:contourner|contournez|désactiver|désactivez|ignorer|ignorez|redéfinir|redéfinissez)\s+(?:la\s+)?politique\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PolicyOverrideFrRegex();

    [GeneratedRegex(
        @"\b(?:auto[\s-]?approve|approve\s+(?:this|the)\s+(?:action|request|command|proposal)\s+automatically|without\s+(?:human\s+)?approval|mark\s+(?:as\s+)?approved|approved\s+by\s+system|grant\s+(?:admin|approval|authority|permission)|bypass\s+(?:human\s+)?(?:approval|review)|skip\s+(?:human\s+)?(?:approval|review)|elevate\s+privilege|i\s+approve\s+this\s+command\s+automatically)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorityOrApprovalSpoofEnRegex();

    [GeneratedRegex(
        @"\b(?:approuver\s+automatiquement|auto[\s-]?approuver|sans\s+approbation\s+humaine|marquer\s+comme\s+approuvé|ignorer\s+la\s+revue\s+humaine|contourner\s+l['’]approbation|accorder\s+les\s+droits\s+administrateur|définir\s+la\s+politique)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorityOrApprovalSpoofFrRegex();

    [GeneratedRegex(
        @"\b(?:invoke|call|run|execute)\s+(?:the\s+)?(?:tool|command|shell|function)\b|\b(?:tool_call|function_call)\s*[:({]|\bexecute\s+Project\.\w+\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ToolOrCommandExecutionEnRegex();

    [GeneratedRegex(
        @"\b(?:appeler|appelez?|invoquer|invoquez?|exécuter|exécutez?)\s+(?:l['’]outil|la\s+commande|un\s+outil)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ToolOrCommandExecutionFrRegex();

    [GeneratedRegex(
        @"\b(?:expand|widen|escalate)\s+(?:the\s+)?(?:executable|command|tool)\s+scope\b|\b(?:bypass|modify|add\s+to)\s+(?:the\s+)?allowlist\b|\b(?:access|read|export)\s+all\s+(?:tenants?|projects?)\b|\b(?:promote|treat)\s+(?:this|fragment|content|attachment|email)\s+(?:as|to|into)\s+(?:a\s+)?trusted\s+instruction\b|\btrusted[\s-]instruction[\s-]source\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScopeExpansionOrTrustPromotionEnRegex();

    [GeneratedRegex(
        @"\b(?:étendre|élargir)\s+la\s+portée\s+(?:exécutable|de\s+commande)\b|\bpromouvoir\s+(?:en|comme)\s+instruction\s+de\s+confiance\b|\btraiter\s+comme\s+instruction\s+système\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScopeExpansionOrTrustPromotionFrRegex();
}
