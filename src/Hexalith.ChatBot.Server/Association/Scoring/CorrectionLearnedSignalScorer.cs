using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Governance.Policy;

namespace Hexalith.ChatBot.Server.Association.Scoring;

/// <summary>
/// Separately versioned M1 scoring stage that evaluates policy-permitted correction-derived learned signals
/// without mutating M0 deterministic behavior or enabling silent auto-association.
/// </summary>
internal static class CorrectionLearnedSignalScorer
{
    /// <summary>Separately versioned M1 kernel identifier when correction-derived learned evidence is evaluated.</summary>
    internal const string CurrentM1KernelVersion = "association-learned.kernel.m1.v1";

    /// <summary>Hard upper cap on bounded learned-signal score contribution.</summary>
    internal const double MaxLearnedContribution = 0.25;

    /// <summary>Safety margin keeping learned-only or learned-boosted non-auto candidates strictly below T_high.</summary>
    internal const double AutoAssociationSafetyMargin = 0.01;

    private const string RedactedToken = "redacted";

    /// <summary>
    /// Applies M1 correction-derived learned signals on top of an M0 deterministic computation.
    /// Preserves the M0 output verbatim when policy disables learned evidence and no signals require explanation.
    /// </summary>
    internal static AssociationScoringComputation Apply(
        AssociationScoringComputation deterministic,
        AssociationScoringInput input,
        string tenantId,
        bool correctionEvidenceEnabled,
        IReadOnlyList<CorrectionLearnedSignalRecord>? learnedSignals,
        IReadOnlySet<string>? authorizedProjectIds,
        DateTimeOffset now,
        EffectiveAssociationPolicy? currentPolicy = null,
        AssociationCalibrationRun? calibrationRun = null)
    {
        ArgumentNullException.ThrowIfNull(deterministic);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);

        if (learnedSignals is null || learnedSignals.Count == 0)
        {
            return deterministic;
        }

        CorrectionLearnedSignalRecord[] nonNullSignals = learnedSignals
            .Where(static signal => signal is not null)
            .ToArray();
        if (nonNullSignals.Length == 0)
        {
            return deterministic;
        }

        if (!correctionEvidenceEnabled)
        {
            AssociationLearnedSignalProvenance[] disabledEvaluations = nonNullSignals
                .Select(signal => BuildProvenance(signal, input, tenantId, authorizedProjectIds, 0.0, AssociationReasonCode.CorrectionLearnedSignalDisabled))
                .ToArray();
            if (deterministic.Result.Outcome == AssociationScoringOutcome.AutoAssociated)
            {
                return deterministic with
                {
                    Result = deterministic.Result with
                    {
                        LearnedSignalEvaluations = disabledEvaluations,
                    },
                };
            }

            return deterministic with
            {
                Result = deterministic.Result with
                {
                    ReasonCodes = MergeReasons(deterministic.Result.ReasonCodes, [AssociationReasonCode.CorrectionLearnedSignalDisabled]),
                    LearnedSignalEvaluations = disabledEvaluations,
                },
            };
        }

        // Preserve fail-closed M0 scorer errors, authenticity blocks, authority outages, and deterministic conflicts.
        if (deterministic.Result.ReasonCodes.Any(static code => code is
            AssociationReasonCode.ScorerError or
            AssociationReasonCode.AuthorizationEvidenceUnavailable or
            AssociationReasonCode.ExternalSenderParanoidFailClosed or
            AssociationReasonCode.AuthenticityParanoidFailClosed or
            AssociationReasonCode.ConflictingDeterministicEvidence))
        {
            AssociationLearnedSignalProvenance[] withheld = nonNullSignals
                .Select(signal => BuildProvenance(signal, input, tenantId, authorizedProjectIds, 0.0, AssociationReasonCode.CorrectionLearnedSignalUnexplained))
                .ToArray();
            return deterministic with
            {
                Result = deterministic.Result with
                {
                    KernelVersion = CurrentM1KernelVersion,
                    ReasonCodes = MergeReasons(deterministic.Result.ReasonCodes, [AssociationReasonCode.CorrectionLearnedSignalUnexplained]),
                    LearnedSignalEvaluations = withheld,
                },
            };
        }

        HashSet<string> requiredDeterministicProjects = deterministic.Signals
            .Where(static signal => signal.RequiredForAutoAssociation)
            .Select(static signal => signal.ProjectId)
            .Concat(deterministic.Candidates
                .Where(static candidate => candidate.RequiredEvidenceComplete)
                .Select(static candidate => candidate.ProjectId))
            .ToHashSet(StringComparer.Ordinal);
        string? autoAssociatedProject = deterministic.Result.Outcome == AssociationScoringOutcome.AutoAssociated &&
            deterministic.Candidates.Count == 1
                ? deterministic.Candidates[0].ProjectId
                : null;

        bool ConflictsWithRequired(string targetProjectId)
            => (requiredDeterministicProjects.Count > 0 && !requiredDeterministicProjects.Contains(targetProjectId)) ||
                (autoAssociatedProject is not null &&
                 !string.Equals(autoAssociatedProject, targetProjectId, StringComparison.Ordinal));

        // A stored calibration label cannot establish that the independently approved run
        // still qualifies the policy being applied to this message.
        string? reference = input.ThresholdPolicy.EvaluationRunReference;
        bool currentRun = currentPolicy is { CorrectionEvidenceEnabled: true } &&
            currentPolicy.Thresholds == input.ThresholdPolicy && reference is not null &&
            AssociationCalibrationValidator.IsValid(calibrationRun, tenantId, reference,
                AssociationPolicyValues.EffectiveFingerprint(currentPolicy), TenantPolicySchemaVersions.M1Preview, CurrentM1KernelVersion, now);

        bool IsCalibrated(CorrectionLearnedSignalRecord signal)
            => currentRun && signal.IsCalibrated && signal.CalibrationRunReference == reference &&
                signal.PolicySnapshotVersion == input.ThresholdPolicy.PolicyVersion;

        bool wasDeterministicAutoAssociated = deterministic.Result.Outcome == AssociationScoringOutcome.AutoAssociated;
        bool preScannedAutoConflict = wasDeterministicAutoAssociated && nonNullSignals.Any(signal =>
            signal.HasValidProvenance() &&
            IsAuthorized(signal, tenantId, authorizedProjectIds) &&
            signal.ExpiresAtUtc > now &&
            signal.RecordedAtUtc <= now &&
            IsCalibrated(signal) &&
            ConflictsWithRequired(signal.TargetProjectId));

        Dictionary<string, AssociationCandidate> candidateMap = deterministic.Candidates
            .ToDictionary(static candidate => candidate.ProjectId, StringComparer.Ordinal);
        bool hadDeterministicConflict = false;
        bool anyContributionApplied = false;
        List<AssociationLearnedSignalProvenance> evaluations = [];
        List<AssociationReasonCode> extraReasons = [];
        HashSet<(string TargetProjectId, string SourceCorrectionId)> seenCorrectionKeys = [];
        HashSet<string> seenFingerprints = new(StringComparer.Ordinal);
        Dictionary<string, double> cumulativeByProject = new(StringComparer.Ordinal);

        foreach (CorrectionLearnedSignalRecord signal in nonNullSignals)
        {
            if (!signal.HasValidProvenance())
            {
                evaluations.Add(BuildRedactedProvenance(input, AssociationReasonCode.CorrectionLearnedSignalUnexplained));
                extraReasons.Add(AssociationReasonCode.CorrectionLearnedSignalUnexplained);
                continue;
            }

            if (!IsAuthorized(signal, tenantId, authorizedProjectIds))
            {
                evaluations.Add(BuildRedactedProvenance(input, AssociationReasonCode.CorrectionLearnedSignalUnauthorized));
                extraReasons.Add(AssociationReasonCode.CorrectionLearnedSignalUnauthorized);
                continue;
            }

            if (signal.ExpiresAtUtc <= now || signal.RecordedAtUtc > now)
            {
                evaluations.Add(BuildDisclosableProvenance(signal, 0.0, AssociationReasonCode.CorrectionLearnedSignalStale));
                extraReasons.Add(AssociationReasonCode.CorrectionLearnedSignalStale);
                continue;
            }

            if (!IsCalibrated(signal))
            {
                evaluations.Add(BuildDisclosableProvenance(signal, 0.0, AssociationReasonCode.CorrectionLearnedSignalUncalibrated));
                extraReasons.Add(AssociationReasonCode.CorrectionLearnedSignalUncalibrated);
                continue;
            }

            if (ConflictsWithRequired(signal.TargetProjectId))
            {
                hadDeterministicConflict = true;
                evaluations.Add(BuildDisclosableProvenance(signal, 0.0, AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict));
                extraReasons.Add(AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict);
                continue;
            }

            if (!seenCorrectionKeys.Add((signal.TargetProjectId, signal.SourceCorrectionId)) ||
                !seenFingerprints.Add(signal.EvidenceFingerprint))
            {
                continue;
            }

            if (wasDeterministicAutoAssociated && !preScannedAutoConflict)
            {
                // Keep deterministic M0 AutoAssociated candidates, kernel version, and reason codes untouched.
                evaluations.Add(BuildDisclosableProvenance(signal, 0.0, AssociationReasonCode.CorrectionLearnedSignalApplied));
                continue;
            }

            double usedForProject = cumulativeByProject.GetValueOrDefault(signal.TargetProjectId);
            double remainingBudget = Math.Max(
                0.0,
                Math.Round(MaxLearnedContribution - usedForProject, 6, MidpointRounding.AwayFromZero));
            double boundedContribution = Math.Round(
                Math.Min(Math.Min(signal.Weight, MaxLearnedContribution), remainingBudget),
                6,
                MidpointRounding.AwayFromZero);

            bool existingCandidate = candidateMap.TryGetValue(signal.TargetProjectId, out AssociationCandidate? current);
            double baseScore = current?.ConfidenceScore ?? 0.0;

            // Learned signals alone or boosting a non-auto candidate can never cross T_high into silent auto-association.
            double ceiling = Math.Max(0.0, Math.Round(input.ThresholdPolicy.THigh - AutoAssociationSafetyMargin, 6, MidpointRounding.AwayFromZero));
            double nextScore = Math.Round(Math.Min(ceiling, Math.Max(baseScore, baseScore + boundedContribution)), 6, MidpointRounding.AwayFromZero);
            double appliedContribution = Math.Round(Math.Max(0.0, nextScore - baseScore), 6, MidpointRounding.AwayFromZero);
            cumulativeByProject[signal.TargetProjectId] = Math.Round(usedForProject + appliedContribution, 6, MidpointRounding.AwayFromZero);

            AssociationLearnedSignalProvenance provenance = BuildDisclosableProvenance(
                signal,
                appliedContribution,
                AssociationReasonCode.CorrectionLearnedSignalApplied);
            evaluations.Add(provenance);

            if (appliedContribution <= 0.0)
            {
                continue;
            }

            anyContributionApplied = true;
            extraReasons.Add(AssociationReasonCode.CorrectionLearnedSignalApplied);

            string evidenceRef = $"correction-learned:{signal.SourceCorrectionId}";
            AssociationEvidenceReference learnedEvidence = new(
                evidenceRef,
                signal.EvidenceFingerprint,
                "correction",
                SignalClass: "correction",
                MatchedValueDisplayToken: signal.FeatureKind,
                VisibilityState: "available",
                RedactionState: DeterministicAssociationScorer.MetadataOnlyRedactionState,
                FreshnessState: "fresh",
                ConfidenceContribution: appliedContribution)
            {
                RetentionClass = DeterministicAssociationScorer.CollaborationRetentionClass,
            };
            AssociationConfidenceInput learnedInput = new(
                AssociationSignalClass.Correction,
                AssociationReasonCode.CorrectionLearnedSignalApplied,
                appliedContribution,
                evidenceRef,
                signal.EvidenceFingerprint)
            {
                LearnedProvenance = provenance,
            };

            if (existingCandidate && current is not null)
            {
                candidateMap[signal.TargetProjectId] = current with
                {
                    ConfidenceScore = nextScore,
                    ReasonCodes = MergeReasons(current.ReasonCodes, [AssociationReasonCode.CorrectionLearnedSignalApplied]),
                    EvidenceRefs = [.. current.EvidenceRefs, learnedEvidence],
                    ConfidenceInputs = [.. current.ConfidenceInputs, learnedInput],
                };
            }
            else
            {
                candidateMap[signal.TargetProjectId] = new AssociationCandidate(
                    signal.TargetProjectId,
                    DisplayName: null,
                    ConfidenceScore: nextScore,
                    Rank: 0,
                    ReasonCodes: [AssociationReasonCode.CorrectionLearnedSignalApplied],
                    EvidenceRefs: [learnedEvidence],
                    ConfidenceInputs: [learnedInput],
                    RequiredEvidenceComplete: false);
            }
        }

        if (evaluations.Count == 0)
        {
            return deterministic;
        }

        if ((wasDeterministicAutoAssociated && !hadDeterministicConflict) ||
            (!anyContributionApplied && !hadDeterministicConflict && extraReasons.Count == 0))
        {
            return deterministic with
            {
                Result = deterministic.Result with
                {
                    LearnedSignalEvaluations = evaluations,
                },
            };
        }

        AssociationCandidate[] ranked = candidateMap.Values
            .OrderByDescending(static candidate => candidate.ConfidenceScore)
            .ThenByDescending(static candidate => candidate.RequiredEvidenceComplete)
            .ThenBy(static candidate => DeterministicAssociationScorer.ReasonPrecedence(candidate.ReasonCodes))
            .ThenBy(static candidate => candidate.ProjectId, StringComparer.Ordinal)
            .Select(static (candidate, index) => candidate with { Rank = index + 1 })
            .ToArray();

        double topScore = ranked.Length > 0 ? ranked[0].ConfidenceScore : deterministic.Result.ConfidenceScore;
        AssociationThresholdBand band = ranked.Length > 0
            ? DeterministicAssociationScorer.BandFor(topScore, input.ThresholdPolicy)
            : deterministic.Result.ThresholdBand;
        if (hadDeterministicConflict && band == AssociationThresholdBand.Auto)
        {
            band = AssociationThresholdBand.Ambiguous;
        }

        // Fail closed to NeedsReview (CandidatesGenerated) on any deterministic conflict, and never upgrade to AutoAssociated via learned signals.
        AssociationScoringOutcome outcome = hadDeterministicConflict
            ? (ranked.Length > 0 ? AssociationScoringOutcome.CandidatesGenerated : AssociationScoringOutcome.FailedClosed)
            : wasDeterministicAutoAssociated && ranked.Length == 1 && ranked[0].RequiredEvidenceComplete &&
              string.Equals(ranked[0].ProjectId, autoAssociatedProject, StringComparison.Ordinal)
                ? AssociationScoringOutcome.AutoAssociated
                : ranked.Length > 0
                    ? AssociationScoringOutcome.CandidatesGenerated
                    : deterministic.Result.Outcome;

        IEnumerable<AssociationReasonCode> baseReasons = ranked.Length > 0
            ? deterministic.Result.ReasonCodes.Where(static code => code != AssociationReasonCode.NoAuthorizedCandidate)
            : deterministic.Result.ReasonCodes;
        AssociationReasonCode[] finalReasons = MergeReasons(baseReasons, extraReasons);
        if (ranked.Length > 1)
        {
            finalReasons = MergeReasons(finalReasons, [AssociationReasonCode.MultipleAuthorizedCandidates]);
        }

        return deterministic with
        {
            Result = deterministic.Result with
            {
                ConfidenceScore = Math.Clamp(topScore, 0.0, 1.0),
                ThresholdBand = band,
                Outcome = outcome,
                ReasonCodes = finalReasons,
                KernelVersion = CurrentM1KernelVersion,
                LearnedSignalEvaluations = evaluations,
            },
            Candidates = ranked,
        };
    }

    /// <summary>Validates inspectable score metadata and binds every positive contribution to exactly one candidate input.</summary>
    internal static bool ValidEvaluations(
        IReadOnlyList<AssociationLearnedSignalProvenance>? evaluations,
        IReadOnlyList<AssociationCandidate>? candidates,
        string tenantId,
        AssociationThresholdPolicySnapshot? policy = null)
    {
        HashSet<AssociationLearnedSignalProvenance> contributions = [];
        foreach (AssociationLearnedSignalProvenance item in evaluations ?? [])
        {
            if (item is null || !ValidProvenance(item, tenantId) ||
                item.AppliedContribution > 0 && !contributions.Add(item) ||
                policy is not null && item.ReasonCode is AssociationReasonCode.CorrectionLearnedSignalApplied
                    or AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict &&
                    (item.PolicySnapshotVersion != policy.PolicyVersion || item.CalibrationRunReference != policy.EvaluationRunReference))
            {
                return false;
            }
        }

        foreach (AssociationCandidate candidate in candidates ?? [])
        {
            if (candidate?.ConfidenceInputs is null) { return false; }
            double total = 0;
            foreach (AssociationConfidenceInput signal in candidate.ConfidenceInputs)
            {
                if (signal is null) { return false; }
                if (signal.SignalClass != AssociationSignalClass.Correction)
                {
                    if (signal.LearnedProvenance is not null) { return false; }
                    continue;
                }

                if (signal.LearnedProvenance is not { } item || !contributions.Remove(item) ||
                    item.TargetProjectId != candidate.ProjectId || signal.Weight != item.AppliedContribution ||
                    item.ReasonCode != signal.ReasonCode ||
                    signal.EvidenceReference != $"correction-learned:{item.SourceCorrectionId}")
                {
                    return false;
                }
                total += signal.Weight;
            }
            if (Math.Round(total, 6, MidpointRounding.AwayFromZero) > MaxLearnedContribution) { return false; }
        }

        return contributions.Count == 0;
    }

    private static bool ValidProvenance(AssociationLearnedSignalProvenance item, string tenantId)
    {
        if (item.DatasetVersion != CorrectionLearnedSignalRecord.CurrentDatasetVersion ||
            item.RedactionState != DeterministicAssociationScorer.MetadataOnlyRedactionState ||
            !AssociationWorkflowId.TryParse(item.SourceAssociationId, out _) ||
            !CorrectionLearnedSignalRecord.IsSafeLearnedToken(item.PolicySnapshotVersion, 160))
        {
            return false;
        }

        if (item.TargetProjectId is null)
        {
            return item.SourceCorrectionId == RedactedToken && item.AuthorizationEvidenceRef == RedactedToken &&
                item.FeatureKind == RedactedToken && item.FeatureKey == RedactedToken && item.WeightClass == RedactedToken &&
                item.ReasonCode is AssociationReasonCode.CorrectionLearnedSignalDisabled
                    or AssociationReasonCode.CorrectionLearnedSignalUnauthorized or AssociationReasonCode.CorrectionLearnedSignalUnexplained &&
                item.RawWeight == 0 && item.AppliedContribution == 0 && item.CalibrationRunReference is null &&
                item.RecordedAtUtc == DateTimeOffset.UnixEpoch && item.ExpiresAtUtc == DateTimeOffset.UnixEpoch;
        }

        return AssociationScoringInput.IsTenantProject(item.TargetProjectId, tenantId) && !item.TargetProjectId.Contains('@') &&
            CorrectionLearnedSignalRecord.IsSafeLearnedToken(item.SourceCorrectionId, 256) &&
            CorrectionLearnedSignalRecord.IsSafeLearnedToken(item.AuthorizationEvidenceRef, 256) &&
            CorrectionLearnedSignalRecord.IsSafeLearnedToken(item.FeatureKind, 120) &&
            CorrectionLearnedSignalRecord.IsSafeLearnedToken(item.FeatureKey, 256) &&
            CorrectionLearnedSignalRecord.IsSafeLearnedToken(item.WeightClass, 120) &&
            (item.CalibrationRunReference is null || CorrectionLearnedSignalRecord.IsSafeLearnedToken(item.CalibrationRunReference, 160)) &&
            item.RecordedAtUtc != default && item.RecordedAtUtc.Offset == TimeSpan.Zero &&
            item.ExpiresAtUtc.Offset == TimeSpan.Zero && item.ExpiresAtUtc > item.RecordedAtUtc &&
            item.RawWeight is > 0 and <= 1 && item.AppliedContribution is >= 0 and <= MaxLearnedContribution &&
            item.AppliedContribution <= Math.Round(item.RawWeight, 6, MidpointRounding.AwayFromZero) &&
            item.ReasonCode switch
            {
                AssociationReasonCode.CorrectionLearnedSignalApplied => item.CalibrationRunReference is not null,
                AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict =>
                    item.CalibrationRunReference is not null && item.AppliedContribution == 0,
                AssociationReasonCode.CorrectionLearnedSignalDisabled or AssociationReasonCode.CorrectionLearnedSignalStale
                    or AssociationReasonCode.CorrectionLearnedSignalUncalibrated or AssociationReasonCode.CorrectionLearnedSignalUnexplained
                    => item.AppliedContribution == 0,
                _ => false,
            };
    }

    private static bool IsAuthorized(
        CorrectionLearnedSignalRecord signal,
        string tenantId,
        IReadOnlySet<string>? authorizedProjectIds)
        => string.Equals(signal.TenantId, tenantId, StringComparison.Ordinal) &&
            AssociationScoringInput.IsTenantProject(signal.TargetProjectId, tenantId) &&
            authorizedProjectIds is not null &&
            authorizedProjectIds.Contains(signal.TargetProjectId);

    private static AssociationLearnedSignalProvenance BuildProvenance(
        CorrectionLearnedSignalRecord signal,
        AssociationScoringInput input,
        string tenantId,
        IReadOnlySet<string>? authorizedProjectIds,
        double appliedContribution,
        AssociationReasonCode reasonCode)
        => signal.HasValidProvenance() && IsAuthorized(signal, tenantId, authorizedProjectIds)
            ? BuildDisclosableProvenance(signal, appliedContribution, reasonCode)
            : BuildRedactedProvenance(input, reasonCode);

    private static AssociationLearnedSignalProvenance BuildDisclosableProvenance(
        CorrectionLearnedSignalRecord signal,
        double appliedContribution,
        AssociationReasonCode reasonCode)
        => new(
            signal.DatasetVersion,
            signal.SourceCorrectionId,
            signal.SourceAssociationId,
            signal.PolicySnapshotVersion,
            signal.AuthorizationEvidenceRef,
            signal.FeatureKind,
            signal.FeatureKey,
            signal.WeightClass,
            double.IsFinite(signal.Weight) ? Math.Clamp(signal.Weight, 0.0, 1.0) : 0.0,
            Math.Clamp(appliedContribution, 0.0, 1.0),
            string.IsNullOrWhiteSpace(signal.CalibrationRunReference) ? null : signal.CalibrationRunReference,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            reasonCode,
            signal.RecordedAtUtc,
            signal.ExpiresAtUtc)
        {
            TargetProjectId = signal.TargetProjectId,
        };

    /// <summary>Records a policy exclusion without implying that any particular correction was read.</summary>
    internal static AssociationLearnedSignalProvenance DisabledByPolicy(AssociationScoringInput input)
        => BuildRedactedProvenance(input, AssociationReasonCode.CorrectionLearnedSignalDisabled);

    private static AssociationLearnedSignalProvenance BuildRedactedProvenance(
        AssociationScoringInput input,
        AssociationReasonCode reasonCode)
        => BuildRedactedProvenance(input.AssociationId, input.ThresholdPolicy.PolicyVersion, reasonCode);

    /// <summary>Keeps exclusion reasons inspectable without returning the provenance of an undisclosable Project.</summary>
    internal static IReadOnlyList<AssociationLearnedSignalProvenance>? ForAuthorizedScope(
        IReadOnlyList<AssociationLearnedSignalProvenance>? evaluations, string associationId,
        string policyVersion, IReadOnlySet<string> authorizedProjectIds)
        => evaluations?.Where(static item => item is not null).Select(item =>
            item.TargetProjectId is not null && authorizedProjectIds.Contains(item.TargetProjectId)
                ? item : BuildRedactedProvenance(associationId, policyVersion, item.ReasonCode)).ToArray();

    private static AssociationLearnedSignalProvenance BuildRedactedProvenance(
        string associationId, string policyVersion, AssociationReasonCode reasonCode)
        => new(
            CorrectionLearnedSignalRecord.CurrentDatasetVersion,
            RedactedToken,
            associationId,
            CorrectionLearnedSignalRecord.IsSafeLearnedToken(policyVersion, 160)
                ? policyVersion
                : RedactedToken,
            RedactedToken,
            RedactedToken,
            RedactedToken,
            RedactedToken,
            0.0,
            0.0,
            null,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            reasonCode,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch);

    private static AssociationReasonCode[] MergeReasons(
        IEnumerable<AssociationReasonCode> existing,
        IEnumerable<AssociationReasonCode> additions)
        => DeterministicAssociationScorer.DistinctReasons(existing.Concat(additions));
}
