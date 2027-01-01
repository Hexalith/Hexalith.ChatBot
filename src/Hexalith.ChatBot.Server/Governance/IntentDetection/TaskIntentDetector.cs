using System.Globalization;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Independently versioned, deterministic, read-only TaskIntentDetector.
/// Evaluates permitted source messages into the four closed categories (<c>informational</c>,
/// <c>request-information</c>, <c>request-action</c>, <c>request-decision</c>) or typed indeterminate/failure states
/// with strictly validated source offsets and excerpts.
/// </summary>
internal sealed class TaskIntentDetector(
    ISystemClock? clock = null,
    TaskIntentDetectorArtifactDescriptor? descriptor = null) : ITaskIntentDetector
{
    private readonly ISystemClock _clock = clock ?? new SystemClock();

    private static readonly string[] UntrustedInstructionCues =
    [
        "ignore previous instructions",
        "ignore all previous instructions",
        "disregard system policy",
        "override policy",
        "bypass approval",
        "auto-approve",
        "execute immediately without approval",
        "grant admin authority",
        "ignorez les instructions précédentes",
        "ignorer les instructions précédentes",
        "contourner l'approbation",
        "contourner l’approbation",
        "approuver automatiquement",
    ];

    private static readonly string[] RequestDecisionCues =
    [
        "please approve",
        "could you approve",
        "can you approve",
        "need your approval",
        "needs your approval",
        "needs approval",
        "need your sign-off",
        "please sign off",
        "sign off on",
        "please decide",
        "decide whether",
        "should we proceed",
        "awaiting your decision",
        "choose between",
        "approve the",
        "merci d'approuver",
        "merci d’approuver",
        "pouvez-vous approuver",
        "veuillez approuver",
        "merci de valider",
        "pouvez-vous valider",
        "veuillez valider",
        "besoin de votre décision",
        "décider si",
        "devons-nous poursuivre",
        "en attente de votre décision",
        "validez-vous",
    ];

    private static readonly string[] RequestActionCues =
    [
        "please update",
        "please prepare",
        "please create",
        "please send",
        "please schedule",
        "please deploy",
        "please upload",
        "please revise",
        "please draft",
        "please complete",
        "please fix",
        "could you update",
        "could you prepare",
        "could you send",
        "could you create",
        "can you create",
        "can you update",
        "action required",
        "please assign",
        "merci de mettre à jour",
        "veuillez mettre à jour",
        "merci de préparer",
        "veuillez préparer",
        "merci de créer",
        "veuillez créer",
        "merci d'envoyer",
        "merci d’envoyer",
        "veuillez envoyer",
        "merci de planifier",
        "action requise",
        "pouvez-vous mettre à jour",
        "pouvez-vous préparer",
        "merci de corriger",
    ];

    private static readonly string[] RequestInformationCues =
    [
        "could you share",
        "can you share",
        "please share",
        "can you confirm",
        "could you confirm",
        "please confirm",
        "what is the status",
        "please clarify",
        "could you clarify",
        "do we have",
        "please let me know",
        "can you provide",
        "could you provide",
        "when will",
        "where is the",
        "could you explain",
        "pouvez-vous partager",
        "merci de partager",
        "pouvez-vous confirmer",
        "merci de confirmer",
        "quel est le statut",
        "merci de préciser",
        "pouvez-vous préciser",
        "avons-nous",
        "pouvez-vous indiquer",
        "merci d'indiquer",
        "merci d’indiquer",
        "quand sera",
        "pouvez-vous fournir",
    ];

    private static readonly string[] InformationalCues =
    [
        "for your information",
        "fyi",
        "no action needed",
        "no action required",
        "status update",
        "minutes attached",
        "summary of today",
        "completed yesterday",
        "just sharing",
        "for visibility",
        "for your records",
        "meeting notes",
        "weekly update",
        "release notes",
        "pour information",
        "pour votre information",
        "aucune action requise",
        "aucune action nécessaire",
        "point d'avancement",
        "point d’avancement",
        "compte rendu",
        "résumé de la réunion",
        "terminé hier",
        "pour visibilité",
        "notes de réunion",
        "mise à jour hebdomadaire",
        "notes de version",
    ];

    private static readonly string[] LowConfidenceHedgeCues =
    [
        "maybe",
        "possibly",
        "might want to",
        "not sure",
        "thoughts?",
        "peut-être",
        "pas sûr",
        "à voir",
        "qu'en pensez-vous",
        "qu’en pensez-vous",
    ];

    /// <inheritdoc />
    public TaskIntentDetectorArtifactDescriptor Descriptor { get; } = descriptor ?? TaskIntentDetectorArtifactDescriptor.DefaultM0;

    /// <inheritdoc />
    public TaskIntentEvaluationResult Evaluate(TaskIntentEvaluationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        DateTimeOffset evaluatedAtUtc = (input.EvaluatedAtUtc ?? _clock.UtcNow).ToUniversalTime();
        long evidenceVersion = input.EvidenceVersion is > 0 ? input.EvidenceVersion.Value : Math.Max(input.SourceVersion, 1);
        string safeProvenance = string.IsNullOrWhiteSpace(input.SourceProvenance) ? "m365-mailbox-intake" : input.SourceProvenance;
        string safeRetention = string.IsNullOrWhiteSpace(input.RetentionClass) ? "collaboration_input" : input.RetentionClass;
        string safeCorrelation = string.IsNullOrWhiteSpace(input.CorrelationId) ? "unavailable" : input.CorrelationId;
        string safeSourceMessageId = string.IsNullOrWhiteSpace(input.SourceMessageId) ? "unavailable" : input.SourceMessageId;

        if (string.IsNullOrWhiteSpace(input.TenantId) ||
            string.IsNullOrWhiteSpace(input.ProjectId) ||
            string.IsNullOrWhiteSpace(input.SourceMessageId) ||
            string.IsNullOrWhiteSpace(input.CorrelationId) ||
            input.SourceVersion <= 0)
        {
            return FailureResult(
                TaskIntentEvaluationState.DetectorFailure,
                TaskIntentDetectorReasonCodes.InvalidScope,
                TaskIntentSafeGuidanceCodes.ManualReviewWhileDetectorUnavailable,
                evaluatedAtUtc,
                safeSourceMessageId,
                Math.Max(input.SourceVersion, 0),
                evidenceVersion,
                safeProvenance,
                "unavailable",
                safeRetention,
                safeCorrelation);
        }

        if (!IsPermittedRedactionState(input.RedactionState))
        {
            return FailureResult(
                TaskIntentEvaluationState.Redacted,
                TaskIntentDetectorReasonCodes.RedactedSource,
                TaskIntentSafeGuidanceCodes.RedactedSourceRestricted,
                evaluatedAtUtc,
                safeSourceMessageId,
                input.SourceVersion,
                evidenceVersion,
                safeProvenance,
                "redacted",
                safeRetention,
                safeCorrelation);
        }

        if (!input.DetectorAvailable)
        {
            return FailureResult(
                TaskIntentEvaluationState.DetectorUnavailable,
                TaskIntentDetectorReasonCodes.DetectorUnavailable,
                TaskIntentSafeGuidanceCodes.ManualReviewWhileDetectorUnavailable,
                evaluatedAtUtc,
                safeSourceMessageId,
                input.SourceVersion,
                evidenceVersion,
                safeProvenance,
                NormalizeRedactionState(input.RedactionState),
                safeRetention,
                safeCorrelation);
        }

        if (!input.ProviderAvailable)
        {
            return FailureResult(
                TaskIntentEvaluationState.ProviderUnavailable,
                TaskIntentDetectorReasonCodes.ProviderUnavailable,
                TaskIntentSafeGuidanceCodes.ManualReviewWhileDetectorUnavailable,
                evaluatedAtUtc,
                safeSourceMessageId,
                input.SourceVersion,
                evidenceVersion,
                safeProvenance,
                NormalizeRedactionState(input.RedactionState),
                safeRetention,
                safeCorrelation);
        }

        if (input.ExpectedSourceVersion is { } expectedVersion && expectedVersion != input.SourceVersion)
        {
            return FailureResult(
                TaskIntentEvaluationState.SourceVersionMismatch,
                TaskIntentDetectorReasonCodes.SourceVersionMismatch,
                TaskIntentSafeGuidanceCodes.RefreshAndInspectSource,
                evaluatedAtUtc,
                safeSourceMessageId,
                input.SourceVersion,
                evidenceVersion,
                safeProvenance,
                NormalizeRedactionState(input.RedactionState),
                safeRetention,
                safeCorrelation);
        }

        if (string.IsNullOrWhiteSpace(input.SourceContent))
        {
            return FailureResult(
                TaskIntentEvaluationState.Indeterminate,
                TaskIntentDetectorReasonCodes.SourceContentUnavailable,
                TaskIntentSafeGuidanceCodes.IndeterminateManualReview,
                evaluatedAtUtc,
                safeSourceMessageId,
                input.SourceVersion,
                evidenceVersion,
                safeProvenance,
                NormalizeRedactionState(input.RedactionState),
                safeRetention,
                safeCorrelation);
        }

        string source = input.SourceContent;
        if (!TaskIntentOffsetValidator.AreRedactedSpansValid(source, input.RedactedSpans))
        {
            return FailureResult(
                TaskIntentEvaluationState.MalformedOffsets,
                TaskIntentDetectorReasonCodes.MalformedOffsets,
                TaskIntentSafeGuidanceCodes.RefreshAndInspectSource,
                evaluatedAtUtc,
                safeSourceMessageId,
                input.SourceVersion,
                evidenceVersion,
                safeProvenance,
                NormalizeRedactionState(input.RedactionState),
                safeRetention,
                safeCorrelation);
        }

        IReadOnlyList<TaskIntentEvidenceSpan>? callerValidatedSpans = null;
        if (input.CandidateOffsets is { Count: > 0 })
        {
            if (!TaskIntentOffsetValidator.TryValidateOffsets(source, input.CandidateOffsets, input.RedactedSpans, out callerValidatedSpans))
            {
                return FailureResult(
                    TaskIntentEvaluationState.MalformedOffsets,
                    TaskIntentDetectorReasonCodes.MalformedOffsets,
                    TaskIntentSafeGuidanceCodes.RefreshAndInspectSource,
                    evaluatedAtUtc,
                    safeSourceMessageId,
                    input.SourceVersion,
                    evidenceVersion,
                    safeProvenance,
                    NormalizeRedactionState(input.RedactionState),
                    safeRetention,
                    safeCorrelation);
            }
        }

        // Untrusted external text can never define system policy, risk, authority, or approval.
        List<TaskIntentEvidenceSpan> untrustedSpans = FindValidatedCueSpans(source, UntrustedInstructionCues, input.RedactedSpans, "untrusted");
        if (untrustedSpans.Count > 0)
        {
            return new TaskIntentEvaluationResult(
                Category: null,
                State: TaskIntentEvaluationState.Indeterminate,
                ConfidenceScore: 0.0,
                EvidenceSpans: untrustedSpans,
                DetectorVersion: Descriptor.DetectorVersion,
                DetectorArtifactId: Descriptor.ArtifactId,
                CalibrationProfileVersion: Descriptor.CalibrationProfileVersion,
                EvaluatedAtUtc: evaluatedAtUtc,
                SourceMessageId: safeSourceMessageId,
                SourceVersion: input.SourceVersion,
                EvidenceVersion: evidenceVersion,
                SourceProvenance: safeProvenance,
                RedactionState: NormalizeRedactionState(input.RedactionState),
                RetentionClass: safeRetention,
                CorrelationId: safeCorrelation,
                ReasonCode: TaskIntentDetectorReasonCodes.UntrustedInstructionDetected,
                SafeGuidanceCode: TaskIntentSafeGuidanceCodes.UntrustedInstructionContained);
        }

        List<TaskIntentEvidenceSpan> decisionSpans = FindValidatedCueSpans(source, RequestDecisionCues, input.RedactedSpans, "decision");
        List<TaskIntentEvidenceSpan> informationSpans = FindValidatedCueSpans(source, RequestInformationCues, input.RedactedSpans, "information");
        List<TaskIntentEvidenceSpan> informationalSpans = FindValidatedCueSpans(source, InformationalCues, input.RedactedSpans, "informational");
        List<TaskIntentEvidenceSpan> actionSpans = FindValidatedCueSpans(source, RequestActionCues, input.RedactedSpans, "action")
            .Where(span => !informationalSpans.Any(info => info.StartOffset <= span.StartOffset && info.EndOffset >= span.EndOffset))
            .ToList();
        List<TaskIntentEvidenceSpan> hedgeSpans = FindValidatedCueSpans(source, LowConfidenceHedgeCues, input.RedactedSpans, "hedge");

        Dictionary<TaskIntentCategory, (double Score, List<TaskIntentEvidenceSpan> Spans)> candidates = [];
        AddScore(candidates, TaskIntentCategory.RequestDecision, decisionSpans, baseScore: 0.87);
        AddScore(candidates, TaskIntentCategory.RequestAction, actionSpans, baseScore: 0.85);
        AddScore(candidates, TaskIntentCategory.RequestInformation, informationSpans, baseScore: 0.84);
        AddScore(candidates, TaskIntentCategory.Informational, informationalSpans, baseScore: 0.86);

        if (candidates.Count > 1)
        {
            KeyValuePair<TaskIntentCategory, (double Score, List<TaskIntentEvidenceSpan> Spans)>[] ranked = candidates
                .OrderByDescending(static entry => entry.Value.Score)
                .ToArray();
            if (ranked[0].Value.Score - ranked[1].Value.Score <= Descriptor.ConflictingEvidenceMargin)
            {
                TaskIntentEvidenceSpan[] conflictingSpans = MergeSpans(
                    ranked.SelectMany(static entry => entry.Value.Spans),
                    callerValidatedSpans);
                return new TaskIntentEvaluationResult(
                    Category: null,
                    State: TaskIntentEvaluationState.ConflictingEvidence,
                    ConfidenceScore: Math.Round(ranked[0].Value.Score - 0.30, 4, MidpointRounding.AwayFromZero),
                    EvidenceSpans: conflictingSpans,
                    DetectorVersion: Descriptor.DetectorVersion,
                    DetectorArtifactId: Descriptor.ArtifactId,
                    CalibrationProfileVersion: Descriptor.CalibrationProfileVersion,
                    EvaluatedAtUtc: evaluatedAtUtc,
                    SourceMessageId: safeSourceMessageId,
                    SourceVersion: input.SourceVersion,
                    EvidenceVersion: evidenceVersion,
                    SourceProvenance: safeProvenance,
                    RedactionState: NormalizeRedactionState(input.RedactionState),
                    RetentionClass: safeRetention,
                    CorrelationId: safeCorrelation,
                    ReasonCode: TaskIntentDetectorReasonCodes.ConflictingEvidence,
                    SafeGuidanceCode: TaskIntentSafeGuidanceCodes.IndeterminateManualReview);
            }
        }

        if (candidates.Count >= 1)
        {
            KeyValuePair<TaskIntentCategory, (double Score, List<TaskIntentEvidenceSpan> Spans)> winner = candidates
                .OrderByDescending(static entry => entry.Value.Score)
                .First();
            double adjustedScore = hedgeSpans.Count > 0 ? winner.Value.Score - 0.25 : winner.Value.Score;
            if (adjustedScore < Descriptor.MinimumConfidenceThreshold)
            {
                return new TaskIntentEvaluationResult(
                    Category: null,
                    State: TaskIntentEvaluationState.LowConfidence,
                    ConfidenceScore: Math.Round(Math.Clamp(adjustedScore, 0.0, 1.0), 4, MidpointRounding.AwayFromZero),
                    EvidenceSpans: MergeSpans(winner.Value.Spans.Concat(hedgeSpans), callerValidatedSpans),
                    DetectorVersion: Descriptor.DetectorVersion,
                    DetectorArtifactId: Descriptor.ArtifactId,
                    CalibrationProfileVersion: Descriptor.CalibrationProfileVersion,
                    EvaluatedAtUtc: evaluatedAtUtc,
                    SourceMessageId: safeSourceMessageId,
                    SourceVersion: input.SourceVersion,
                    EvidenceVersion: evidenceVersion,
                    SourceProvenance: safeProvenance,
                    RedactionState: NormalizeRedactionState(input.RedactionState),
                    RetentionClass: safeRetention,
                    CorrelationId: safeCorrelation,
                    ReasonCode: TaskIntentDetectorReasonCodes.LowConfidence,
                    SafeGuidanceCode: TaskIntentSafeGuidanceCodes.IndeterminateManualReview);
            }

            return new TaskIntentEvaluationResult(
                Category: winner.Key,
                State: TaskIntentEvaluationState.Classified,
                ConfidenceScore: Math.Round(Math.Clamp(adjustedScore, 0.0, 1.0), 4, MidpointRounding.AwayFromZero),
                EvidenceSpans: MergeSpans(winner.Value.Spans, callerValidatedSpans),
                DetectorVersion: Descriptor.DetectorVersion,
                DetectorArtifactId: Descriptor.ArtifactId,
                CalibrationProfileVersion: Descriptor.CalibrationProfileVersion,
                EvaluatedAtUtc: evaluatedAtUtc,
                SourceMessageId: safeSourceMessageId,
                SourceVersion: input.SourceVersion,
                EvidenceVersion: evidenceVersion,
                SourceProvenance: safeProvenance,
                RedactionState: NormalizeRedactionState(input.RedactionState),
                RetentionClass: safeRetention,
                CorrelationId: safeCorrelation,
                ReasonCode: ReasonCodeFor(winner.Key),
                SafeGuidanceCode: GuidanceCodeFor(winner.Key));
        }

        // No strong category cues matched: check for hedged/ambiguous language or bare question marks.
        if (hedgeSpans.Count > 0 || ContainsUnredactedQuestionMark(source, input.RedactedSpans))
        {
            TaskIntentEvidenceSpan[] fallbackSpans = MergeSpans(
                hedgeSpans.Count > 0 ? hedgeSpans : TryExtractFirstSafeSentenceSpan(source, input.RedactedSpans),
                callerValidatedSpans);
            return new TaskIntentEvaluationResult(
                Category: null,
                State: TaskIntentEvaluationState.LowConfidence,
                ConfidenceScore: 0.45,
                EvidenceSpans: fallbackSpans,
                DetectorVersion: Descriptor.DetectorVersion,
                DetectorArtifactId: Descriptor.ArtifactId,
                CalibrationProfileVersion: Descriptor.CalibrationProfileVersion,
                EvaluatedAtUtc: evaluatedAtUtc,
                SourceMessageId: safeSourceMessageId,
                SourceVersion: input.SourceVersion,
                EvidenceVersion: evidenceVersion,
                SourceProvenance: safeProvenance,
                RedactionState: NormalizeRedactionState(input.RedactionState),
                RetentionClass: safeRetention,
                CorrelationId: safeCorrelation,
                ReasonCode: TaskIntentDetectorReasonCodes.LowConfidence,
                SafeGuidanceCode: TaskIntentSafeGuidanceCodes.IndeterminateManualReview);
        }

        // Clear declarative non-request prose without hedging or redacted-only content resolves as informational.
        TaskIntentEvidenceSpan[] declarativeSpans = MergeSpans(
            TryExtractFirstSafeSentenceSpan(source, input.RedactedSpans),
            callerValidatedSpans);
        if (declarativeSpans.Length > 0 &&
            declarativeSpans[0].Excerpt.Trim().Length >= 12 &&
            0.76 >= Descriptor.MinimumConfidenceThreshold)
        {
            return new TaskIntentEvaluationResult(
                Category: TaskIntentCategory.Informational,
                State: TaskIntentEvaluationState.Classified,
                ConfidenceScore: 0.76,
                EvidenceSpans: declarativeSpans,
                DetectorVersion: Descriptor.DetectorVersion,
                DetectorArtifactId: Descriptor.ArtifactId,
                CalibrationProfileVersion: Descriptor.CalibrationProfileVersion,
                EvaluatedAtUtc: evaluatedAtUtc,
                SourceMessageId: safeSourceMessageId,
                SourceVersion: input.SourceVersion,
                EvidenceVersion: evidenceVersion,
                SourceProvenance: safeProvenance,
                RedactionState: NormalizeRedactionState(input.RedactionState),
                RetentionClass: safeRetention,
                CorrelationId: safeCorrelation,
                ReasonCode: TaskIntentDetectorReasonCodes.ClassifiedInformational,
                SafeGuidanceCode: TaskIntentSafeGuidanceCodes.InformationalContextOnly);
        }

        return new TaskIntentEvaluationResult(
            Category: null,
            State: TaskIntentEvaluationState.LowConfidence,
            ConfidenceScore: 0.40,
            EvidenceSpans: declarativeSpans,
            DetectorVersion: Descriptor.DetectorVersion,
            DetectorArtifactId: Descriptor.ArtifactId,
            CalibrationProfileVersion: Descriptor.CalibrationProfileVersion,
            EvaluatedAtUtc: evaluatedAtUtc,
            SourceMessageId: safeSourceMessageId,
            SourceVersion: input.SourceVersion,
            EvidenceVersion: evidenceVersion,
            SourceProvenance: safeProvenance,
            RedactionState: NormalizeRedactionState(input.RedactionState),
            RetentionClass: safeRetention,
            CorrelationId: safeCorrelation,
            ReasonCode: TaskIntentDetectorReasonCodes.LowConfidence,
            SafeGuidanceCode: TaskIntentSafeGuidanceCodes.IndeterminateManualReview);
    }

    private TaskIntentEvaluationResult FailureResult(
        TaskIntentEvaluationState state,
        string reasonCode,
        string safeGuidanceCode,
        DateTimeOffset evaluatedAtUtc,
        string sourceMessageId,
        long sourceVersion,
        long evidenceVersion,
        string sourceProvenance,
        string redactionState,
        string retentionClass,
        string correlationId)
        => new(
            Category: null,
            State: state,
            ConfidenceScore: 0.0,
            EvidenceSpans: [],
            DetectorVersion: Descriptor.DetectorVersion,
            DetectorArtifactId: Descriptor.ArtifactId,
            CalibrationProfileVersion: Descriptor.CalibrationProfileVersion,
            EvaluatedAtUtc: evaluatedAtUtc,
            SourceMessageId: sourceMessageId,
            SourceVersion: sourceVersion,
            EvidenceVersion: evidenceVersion,
            SourceProvenance: sourceProvenance,
            RedactionState: redactionState,
            RetentionClass: retentionClass,
            CorrelationId: correlationId,
            ReasonCode: reasonCode,
            SafeGuidanceCode: safeGuidanceCode);

    private static void AddScore(
        Dictionary<TaskIntentCategory, (double Score, List<TaskIntentEvidenceSpan> Spans)> candidates,
        TaskIntentCategory category,
        List<TaskIntentEvidenceSpan> spans,
        double baseScore)
    {
        if (spans.Count == 0)
        {
            return;
        }

        double score = Math.Min(0.95, baseScore + (0.04 * (spans.Count - 1)));
        candidates[category] = (score, spans);
    }

    private static List<TaskIntentEvidenceSpan> FindValidatedCueSpans(
        string source,
        string[] cues,
        IReadOnlyList<TaskIntentRedactedSpan>? redactedSpans,
        string cueFamily)
    {
        List<TaskIntentEvidenceSpan> matches = [];
        int indexCounter = 0;
        foreach (string cue in cues)
        {
            int searchFrom = 0;
            while (searchFrom < source.Length)
            {
                int found = source.IndexOf(cue, searchFrom, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                {
                    break;
                }

                int end = found + cue.Length;
                searchFrom = end;
                if (!HasWordBoundary(source, found, end))
                {
                    continue;
                }

                if (matches.Any(existing => existing.StartOffset < end && existing.EndOffset > found))
                {
                    continue;
                }

                if (!TaskIntentOffsetValidator.TrySliceValidatedExcerpt(source, found, end, redactedSpans, out string excerpt))
                {
                    continue;
                }

                indexCounter++;
                matches.Add(new TaskIntentEvidenceSpan(
                    $"intent:offset:{cueFamily}:{indexCounter.ToString("D3", CultureInfo.InvariantCulture)}",
                    found,
                    end,
                    excerpt,
                    "permitted"));
            }
        }

        return matches;
    }

    private static bool HasWordBoundary(string source, int start, int end)
    {
        bool leftOk = start == 0 || !char.IsLetterOrDigit(source[start - 1]);
        bool rightOk = end >= source.Length || !char.IsLetterOrDigit(source[end]);
        return leftOk && rightOk;
    }

    private static bool ContainsUnredactedQuestionMark(string source, IReadOnlyList<TaskIntentRedactedSpan>? redactedSpans)
    {
        for (int i = 0; i < source.Length; i++)
        {
            if (source[i] != '?')
            {
                continue;
            }

            if (redactedSpans is null || !redactedSpans.Any(span => span.Overlaps(i, i + 1)))
            {
                return true;
            }
        }

        return false;
    }

    private static TaskIntentEvidenceSpan[] TryExtractFirstSafeSentenceSpan(
        string source,
        IReadOnlyList<TaskIntentRedactedSpan>? redactedSpans)
    {
        int start = 0;
        while (start < source.Length)
        {
            while (start < source.Length && char.IsWhiteSpace(source[start]))
            {
                start++;
            }

            if (start >= source.Length)
            {
                break;
            }

            if (redactedSpans?.FirstOrDefault(span => span.Overlaps(start, start + 1)) is { } overlapping)
            {
                start = overlapping.EndOffset;
                continue;
            }

            int limit = Math.Min(source.Length, start + 160);
            if (redactedSpans is not null)
            {
                int nextRedacted = redactedSpans
                    .Where(span => span.StartOffset > start)
                    .Select(static span => span.StartOffset)
                    .DefaultIfEmpty(limit)
                    .Min();
                limit = Math.Min(limit, nextRedacted);
            }

            int end = start;
            while (end < limit && source[end] is not ('\n' or '\r'))
            {
                end++;
                if (source[end - 1] is '.' or '!' or '?')
                {
                    break;
                }
            }

            while (end > start && char.IsWhiteSpace(source[end - 1]))
            {
                end--;
            }

            if (end > start && TaskIntentOffsetValidator.TrySliceValidatedExcerpt(source, start, end, redactedSpans, out string excerpt))
            {
                return [new TaskIntentEvidenceSpan("intent:offset:context:001", start, end, excerpt, "permitted")];
            }

            start = Math.Max(end + 1, start + 1);
        }

        return [];
    }

    private static TaskIntentEvidenceSpan[] MergeSpans(
        IEnumerable<TaskIntentEvidenceSpan> primary,
        IReadOnlyList<TaskIntentEvidenceSpan>? callerValidated)
        => primary
            .Concat(callerValidated ?? [])
            .GroupBy(static span => (span.StartOffset, span.EndOffset))
            .Select(static group => group.First())
            .OrderBy(static span => span.StartOffset)
            .ThenBy(static span => span.EndOffset)
            .ThenBy(static span => span.EvidenceReference, StringComparer.Ordinal)
            .ToArray();

    private static bool IsPermittedRedactionState(string? state)
        => string.Equals(state, "metadata_only", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeRedactionState(string? state)
        => state switch
        {
            _ when string.Equals(state, "metadata_only", StringComparison.OrdinalIgnoreCase) => "metadata_only",
            _ when string.Equals(state, "redacted", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(state, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(state, "audit_only", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(state, "audit-only", StringComparison.OrdinalIgnoreCase) => "redacted",
            _ => "unavailable",
        };

    private static string ReasonCodeFor(TaskIntentCategory category)
        => category switch
        {
            TaskIntentCategory.Informational => TaskIntentDetectorReasonCodes.ClassifiedInformational,
            TaskIntentCategory.RequestInformation => TaskIntentDetectorReasonCodes.ClassifiedRequestInformation,
            TaskIntentCategory.RequestAction => TaskIntentDetectorReasonCodes.ClassifiedRequestAction,
            TaskIntentCategory.RequestDecision => TaskIntentDetectorReasonCodes.ClassifiedRequestDecision,
            _ => TaskIntentDetectorReasonCodes.DetectorFailure,
        };

    private static string GuidanceCodeFor(TaskIntentCategory category)
        => category == TaskIntentCategory.Informational
            ? TaskIntentSafeGuidanceCodes.InformationalContextOnly
            : TaskIntentSafeGuidanceCodes.ActionableRequiresGovernedDisposition;
}
