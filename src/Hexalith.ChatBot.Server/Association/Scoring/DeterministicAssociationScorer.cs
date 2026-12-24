using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Association.Scoring;

internal sealed class DeterministicAssociationScorer
{
    // The v1 default remains part of the stored coarse idempotency key.
    public const string LegacyKernelVersion = "association-deterministic.kernel.m0.v1";
    public const string PreviousKernelVersion = "association-deterministic.kernel.m0.v2";
    public const string CurrentKernelVersion = "association-deterministic.kernel.m0.v3";
    public const string ResultSchemaVersion = "chatbot.association-scoring-result.v1";
    public const string MetadataOnlyRedactionState = "metadata_only";
    public const string CollaborationRetentionClass = "collaboration_input";

    public static AssociationScoringComputation Score(AssociationScoringInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        AssociationThresholdPolicySnapshot policy = input.ThresholdPolicy;
        if (!AssociationThresholdPolicyValidator.IsValid(policy) || input.MalformedClaims)
        {
            return FailedClosed(input, AssociationReasonCode.ScorerError);
        }

        if (input.PreparationFailure is { } preparationFailure)
        {
            return FailedClosed(input, preparationFailure,
                preparationFailure == AssociationReasonCode.AuthorizationEvidenceUnavailable ? "authorization-evidence-unavailable" : null);
        }

        if (!input.DirectoryAvailable)
        {
            return FailedClosed(input, AssociationReasonCode.AuthorizationEvidenceUnavailable, "authorization-evidence-unavailable");
        }

        HashSet<AssociationDeterministicSignal> claims = (input.Signals ?? [])
            .OfType<AssociationDeterministicSignal>()
            .Where(AssociationScoringInput.IsM0Signal)
            .ToHashSet();

        ProjectAssociationCandidateEvidence[] eligible = [.. (input.AuthorizedCandidates ?? [])
            .OfType<ProjectAssociationCandidateEvidence>()
            .Select(candidate => candidate with
            {
                Signals = [.. (candidate.Signals ?? []).OfType<AssociationDeterministicSignal>()
                    .Where(signal => signal.ProjectId == candidate.ProjectId && claims.Contains(signal))],
            })
            .Where(static candidate => candidate.Signals.Count > 0)
            .GroupBy(static candidate => candidate.ProjectId, StringComparer.Ordinal)
            .Select(static group => new ProjectAssociationCandidateEvidence(
                group.Key,
                group.Select(static candidate => candidate.DisplayName).Distinct(StringComparer.Ordinal).Take(2).ToArray() is [var displayName]
                    ? displayName
                    : null,
                [.. AssociationScoringInput.OrderSignals(group.SelectMany(static candidate => candidate.Signals)
                    .Select(static signal => signal.Weight == 0.0 ? signal with { Weight = 0.0 } : signal).Distinct())]))];

        AssociationDeterministicSignal[] signals = [.. AssociationScoringInput.OrderSignals(eligible.SelectMany(static candidate => candidate.Signals))];
        if (signals.Any(static signal => !AssociationScoringInput.IsWellFormed(signal)))
        {
            return FailedClosed(input, AssociationReasonCode.ScorerError);
        }

        if (HasConflictingEvidence(signals))
        {
            return FailedClosed(input, AssociationReasonCode.ConflictingDeterministicEvidence);
        }

        AssociationDeterministicSignal[] required = [.. claims.Where(static signal => signal.RequiredForAutoAssociation)];
        AssociationCandidate[] candidates = eligible
            .Select(candidate => ScoreCandidate(candidate, required, input.RequiredEvidence))
            .Where(static candidate => candidate.ConfidenceScore > 0.0)
            .OrderByDescending(static candidate => candidate.ConfidenceScore)
            .ThenByDescending(static candidate => candidate.RequiredEvidenceComplete)
            .ThenBy(static candidate => ReasonPrecedence(candidate.ReasonCodes))
            .ThenBy(static candidate => candidate.ProjectId, StringComparer.Ordinal)
            .Select(static (candidate, index) => candidate with { Rank = index + 1 })
            .ToArray();

        AssociationExclusion[] exclusions = [.. (input.Exclusions ?? [])
            .OfType<AssociationExclusion>()
            .Where(static exclusion => IsDisclosableExclusion(exclusion))
            .Where(exclusion => claims.Any(signal => signal.ProjectId == exclusion.ProjectId &&
                signal.EvidenceReference == exclusion.EvidenceReference && signal.EvidenceFingerprint == exclusion.EvidenceFingerprint &&
                AssociationScoringInput.IsWellFormed(signal)))
            .Where(exclusion => exclusion.State is AssociationExclusionState.Conflict or AssociationExclusionState.Stale or AssociationExclusionState.Unavailable ||
                !eligible.Any(candidate => candidate.ProjectId == exclusion.ProjectId))
            .Distinct()
            .OrderBy(static exclusion => exclusion.ProjectId, StringComparer.Ordinal)
            .ThenBy(static exclusion => exclusion.State)
            .ThenBy(static exclusion => exclusion.ReasonCode)
            .ThenBy(static exclusion => exclusion.EvidenceReference, StringComparer.Ordinal)
            .ThenBy(static exclusion => exclusion.EvidenceFingerprint, StringComparer.Ordinal)];

        if (exclusions.Any(static exclusion => exclusion.State == AssociationExclusionState.Conflict))
        {
            return FailedClosed(input, AssociationReasonCode.ConflictingDeterministicEvidence);
        }

        if (exclusions.Any(static exclusion => exclusion.State is AssociationExclusionState.Stale or AssociationExclusionState.Unavailable))
        {
            return FailedClosed(input, AssociationReasonCode.AuthorizationEvidenceUnavailable, "authorization-evidence-unavailable");
        }

        if (candidates.Length == 0)
        {
            AssociationScoringResult noCandidates = Result(
                input,
                0.0,
                AssociationThresholdBand.FailClosed,
                AssociationScoringOutcome.FailedClosed,
                [AssociationReasonCode.NoAuthorizedCandidate]);
            return ApplyStrictness(new AssociationScoringComputation(noCandidates, [], exclusions, []), input);
        }

        double topScore = candidates[0].ConfidenceScore;
        AssociationThresholdBand band = BandFor(topScore, policy);
        bool singleRequiredCandidate = candidates.Length == 1 && candidates[0].RequiredEvidenceComplete;
        AssociationScoringOutcome outcome = band == AssociationThresholdBand.Auto && singleRequiredCandidate && !input.OwnerConversationAmbiguous
            ? AssociationScoringOutcome.AutoAssociated
            : AssociationScoringOutcome.CandidatesGenerated;
        AssociationReasonCode disposition = candidates.Length > 1
            ? AssociationReasonCode.MultipleAuthorizedCandidates
            : singleRequiredCandidate
                ? AssociationReasonCode.RequiredEvidencePresent
                : AssociationReasonCode.MissingRequiredEvidence;
        AssociationReasonCode[] reasons = input.OwnerConversationAmbiguous
            ? [.. candidates[0].ReasonCodes, disposition, AssociationReasonCode.ConflictingDeterministicEvidence]
            : [.. candidates[0].ReasonCodes, disposition];

        HashSet<string> rankedProjects = candidates.Select(static candidate => candidate.ProjectId).ToHashSet(StringComparer.Ordinal);
        return ApplyStrictness(new AssociationScoringComputation(
            Result(input, topScore, band, outcome, DistinctReasons(reasons)),
            candidates,
            exclusions,
            [.. signals.Where(signal => rankedProjects.Contains(signal.ProjectId))]), input);
    }

    private static AssociationCandidate ScoreCandidate(
        ProjectAssociationCandidateEvidence candidate,
        IReadOnlyList<AssociationDeterministicSignal> required,
        IReadOnlyList<AssociationSignalClass>? requiredClasses)
    {
        IReadOnlyList<AssociationDeterministicSignal> signals = candidate.Signals;
        AssociationReasonCode[] reasons = DistinctReasons(signals.Select(ReasonForSignal));
        AssociationEvidenceReference[] evidence = [.. signals.Select(static signal => new AssociationEvidenceReference(
            signal.EvidenceReference,
            signal.EvidenceFingerprint,
            SignalClassWireToken(signal.SignalClass)))];
        AssociationConfidenceInput[] confidenceInputs = [.. signals.Select(static signal => new AssociationConfidenceInput(
            signal.SignalClass,
            ReasonForSignal(signal),
            signal.Weight,
            signal.EvidenceReference,
            signal.EvidenceFingerprint))];
        double score = Math.Min(1.0, confidenceInputs.Sum(static confidence => confidence.Weight));
        bool requiredEvidenceComplete = requiredClasses is null
            ? required.Count > 0 && required.All(signals.Contains)
            : signals.Count > 0 && requiredClasses.All(signalClass => signals.Any(signal => signal.SignalClass == signalClass));

        return new AssociationCandidate(
            candidate.ProjectId,
            candidate.DisplayName,
            Math.Round(score, 6, MidpointRounding.AwayFromZero),
            0,
            reasons,
            evidence,
            confidenceInputs,
            requiredEvidenceComplete);
    }

    private static AssociationScoringComputation FailedClosed(
        AssociationScoringInput input,
        AssociationReasonCode reason,
        string? routingReason = null)
        => new(
            Result(input, 0.0, AssociationThresholdBand.FailClosed, AssociationScoringOutcome.FailedClosed, [reason])
                with { RoutingReason = routingReason },
            [],
            [],
            []);

    internal static bool IsDisclosableExclusion(AssociationExclusion exclusion)
        => (exclusion.State, exclusion.ReasonCode) is
            (AssociationExclusionState.Archived, AssociationReasonCode.NoAuthorizedCandidate) or
            (AssociationExclusionState.Stale or AssociationExclusionState.Unavailable, AssociationReasonCode.AuthorizationEvidenceUnavailable) or
            (AssociationExclusionState.Ambiguous, AssociationReasonCode.MultipleAuthorizedCandidates) or
            (AssociationExclusionState.Conflict, AssociationReasonCode.ConflictingDeterministicEvidence);

    private static AssociationScoringResult Result(
        AssociationScoringInput input,
        double score,
        AssociationThresholdBand band,
        AssociationScoringOutcome outcome,
        IReadOnlyList<AssociationReasonCode> reasons)
        => new(
            double.IsFinite(score) ? Math.Clamp(score, 0.0, 1.0) : 0.0,
            band,
            outcome,
            reasons,
            input.RequiredEvidence is null ? PreviousKernelVersion : CurrentKernelVersion,
            input.DetectedAt.ToUniversalTime(),
            input.SourceMailboxId,
            input.IntakeId,
            input.SourceConversationId,
            input.SourceThreadId,
            input.CorrelationId,
            MetadataOnlyRedactionState,
            CollaborationRetentionClass,
            ResultSchemaVersion,
            input.ExternalSender,
            EffectiveStrictness(input).Policy,
            null);

    private static AssociationScoringComputation ApplyStrictness(
        AssociationScoringComputation computation,
        AssociationScoringInput input)
    {
        StrictnessEvaluation strictness = EffectiveStrictness(input);
        AssociationReasonCode[] policyReasons = strictness.Reason is null ? [] : [strictness.Reason.Value];
        bool hasExternalSenderRisk = input.ExternalSender?.ExternalSender == true;
        bool hasAuthenticityRisk = HasHighRiskAuthenticityPosture(input.Authenticity);
        if (!hasExternalSenderRisk && !hasAuthenticityRisk)
        {
            return computation with
            {
                Result = computation.Result with
                {
                    StrictnessPolicy = strictness.Policy,
                    RoutingReason = StrictnessPolicyReasonToken(strictness.Reason),
                    ReasonCodes = DistinctReasons([.. computation.Result.ReasonCodes, .. policyReasons]),
                },
            };
        }

        return strictness.Policy.Strictness switch
        {
            MailboxAuthenticityStrictness.Permissive => computation with
            {
                Result = computation.Result with
                {
                    StrictnessPolicy = strictness.Policy,
                    RoutingReason = "permissive",
                    ReasonCodes = DistinctReasons([.. computation.Result.ReasonCodes, .. policyReasons]),
                },
            },
            MailboxAuthenticityStrictness.Paranoid => new AssociationScoringComputation(
                computation.Result with
                {
                    ThresholdBand = AssociationThresholdBand.FailClosed,
                    Outcome = AssociationScoringOutcome.FailedClosed,
                    ReasonCodes = DistinctReasons([
                        .. computation.Result.ReasonCodes,
                        .. StrictnessRiskReasons(
                            hasExternalSenderRisk,
                            hasAuthenticityRisk,
                            AssociationReasonCode.ExternalSenderParanoidFailClosed,
                            AssociationReasonCode.AuthenticityParanoidFailClosed),
                        .. policyReasons,
                    ]),
                    StrictnessPolicy = strictness.Policy,
                    RoutingReason = RoutingReason(
                        hasExternalSenderRisk,
                        hasAuthenticityRisk,
                        "strictness-paranoid-fail-closed"),
                },
                [],
                computation.Exclusions,
                []),
            _ when computation.Result.Outcome == AssociationScoringOutcome.AutoAssociated => computation with
            {
                Result = computation.Result with
                {
                    Outcome = AssociationScoringOutcome.CandidatesGenerated,
                    ReasonCodes = DistinctReasons([
                        .. computation.Result.ReasonCodes,
                        .. StrictnessRiskReasons(
                            hasExternalSenderRisk,
                            hasAuthenticityRisk,
                            AssociationReasonCode.ExternalSenderStrictReview,
                            AssociationReasonCode.AuthenticityStrictReview),
                        .. policyReasons,
                    ]),
                    StrictnessPolicy = strictness.Policy,
                    RoutingReason = RoutingReason(
                        hasExternalSenderRisk,
                        hasAuthenticityRisk,
                        "strictness-strict-review"),
                },
            },
            _ => computation with
            {
                Result = computation.Result with
                {
                    ReasonCodes = DistinctReasons([
                        .. computation.Result.ReasonCodes,
                        .. StrictnessRiskReasons(
                            hasExternalSenderRisk,
                            hasAuthenticityRisk,
                            AssociationReasonCode.ExternalSenderStrictReview,
                            AssociationReasonCode.AuthenticityStrictReview),
                        .. policyReasons,
                    ]),
                    StrictnessPolicy = strictness.Policy,
                    RoutingReason = RoutingReason(
                        hasExternalSenderRisk,
                        hasAuthenticityRisk,
                        "strictness-strict-review"),
                },
            },
        };
    }

    private static bool HasHighRiskAuthenticityPosture(MailboxAuthenticityMetadata? authenticity)
        => authenticity is not null &&
            (authenticity.HeaderInspection?.Discrepancies is { Count: > 0 } ||
                (authenticity.AuthenticationResults is not null &&
                    (IsHighRiskVerdict(authenticity.AuthenticationResults.Spf) ||
                        IsHighRiskVerdict(authenticity.AuthenticationResults.Dkim) ||
                        IsHighRiskVerdict(authenticity.AuthenticationResults.Dmarc) ||
                        IsHighRiskVerdict(authenticity.AuthenticationResults.CompositeAuthentication))));

    private static bool IsHighRiskVerdict(MailboxAuthenticationVerdictKind verdict)
        => verdict is
            MailboxAuthenticationVerdictKind.Fail or
            MailboxAuthenticationVerdictKind.SoftFail or
            MailboxAuthenticationVerdictKind.TempError or
            MailboxAuthenticationVerdictKind.PermError or
            MailboxAuthenticationVerdictKind.Unknown or
            MailboxAuthenticationVerdictKind.Malformed or
            MailboxAuthenticationVerdictKind.Ambiguous;

    private static IEnumerable<AssociationReasonCode> StrictnessRiskReasons(
        bool hasExternalSenderRisk,
        bool hasAuthenticityRisk,
        AssociationReasonCode externalReason,
        AssociationReasonCode authenticityReason)
    {
        if (hasExternalSenderRisk)
        {
            yield return externalReason;
        }

        if (hasAuthenticityRisk)
        {
            yield return authenticityReason;
        }
    }

    private static string RoutingReason(bool hasExternalSenderRisk, bool hasAuthenticityRisk, string suffix)
        => (hasExternalSenderRisk, hasAuthenticityRisk) switch
        {
            (true, true) => $"external-sender-authenticity-{suffix}",
            (true, false) => $"external-sender-{suffix}",
            (false, true) => $"authenticity-{suffix}",
            _ => suffix,
        };

    // Emit a finite kebab-case wire token for the routing reason rather than the C# enum identifier, so the
    // no-risk defaulted-policy branch stays consistent with the finite tokens used by every other branch.
    private static string? StrictnessPolicyReasonToken(AssociationReasonCode? reason)
        => reason switch
        {
            AssociationReasonCode.AuthenticityStrictnessPolicyUnavailable => "authenticity-strictness-policy-unavailable",
            AssociationReasonCode.AuthenticityStrictnessPolicyInvalid => "authenticity-strictness-policy-invalid",
            _ => null,
        };

    private static StrictnessEvaluation EffectiveStrictness(AssociationScoringInput input)
    {
        if (input.StrictnessPolicy is null)
        {
            return new StrictnessEvaluation(
                new MailboxAuthenticityStrictnessPolicySnapshot(
                    MailboxAuthenticityStrictness.Strict,
                    "policy-unavailable",
                    "policy-unavailable"),
                AssociationReasonCode.AuthenticityStrictnessPolicyUnavailable);
        }

        if (!Enum.IsDefined(input.StrictnessPolicy.Strictness))
        {
            return new StrictnessEvaluation(
                input.StrictnessPolicy with
                {
                    Strictness = MailboxAuthenticityStrictness.Strict,
                    ReasonCode = "policy-invalid",
                },
                AssociationReasonCode.AuthenticityStrictnessPolicyInvalid);
        }

        return new StrictnessEvaluation(input.StrictnessPolicy, null);
    }

    /// <summary>Classifies a candidate using the captured policy thresholds.</summary>
    internal static AssociationThresholdBand BandFor(double score, AssociationThresholdPolicySnapshot policy)
        => score >= policy.THigh
            ? AssociationThresholdBand.Auto
            : score >= policy.TLow
                ? AssociationThresholdBand.Ambiguous
                : AssociationThresholdBand.FailClosed;

    private static bool HasConflictingEvidence(IReadOnlyList<AssociationDeterministicSignal> signals)
        => signals.Where(static signal => signal.RequiredForAutoAssociation)
                .Select(static signal => signal.ProjectId).Distinct(StringComparer.Ordinal).Skip(1).Any() ||
            signals.GroupBy(static signal => (signal.ProjectId, signal.EvidenceFingerprint)).Any(static group => group.Skip(1).Any()) ||
            signals.GroupBy(static signal => (signal.ProjectId, signal.EvidenceReference)).Any(static group => group.Skip(1).Any());

    private static AssociationReasonCode ReasonForSignal(AssociationDeterministicSignal signal)
        => signal.SignalClass switch
        {
            AssociationSignalClass.ExplicitProjectIdentifier => AssociationReasonCode.ExplicitProjectIdentifierMatched,
            AssociationSignalClass.MailboxRoutingRule => AssociationReasonCode.MailboxRoutingRuleMatched,
            AssociationSignalClass.ConversationThreadIdentifier => AssociationReasonCode.ConversationThreadMatched,
            _ => AssociationReasonCode.ScorerError,
        };

    /// <summary>Maps a signal class to its stable evidence token.</summary>
    internal static string SignalClassWireToken(AssociationSignalClass signalClass)
        => signalClass switch
        {
            AssociationSignalClass.ExplicitProjectIdentifier => "explicit-project-identifier",
            AssociationSignalClass.MailboxRoutingRule => "mailbox-routing-rule",
            AssociationSignalClass.ConversationThreadIdentifier => "conversation-thread-identifier",
            AssociationSignalClass.Correction => "correction",
            _ => "unknown",
        };

    internal static int ReasonPrecedence(IReadOnlyList<AssociationReasonCode> reasons)
        => reasons
            .Select(static reason => reason switch
            {
                AssociationReasonCode.ExplicitProjectIdentifierMatched => 0,
                AssociationReasonCode.MailboxRoutingRuleMatched => 1,
                AssociationReasonCode.ConversationThreadMatched => 2,
                AssociationReasonCode.CorrectionLearnedSignalApplied => 3,
                _ => 100,
            })
            .DefaultIfEmpty(100)
            .Min();

    internal static AssociationReasonCode[] DistinctReasons(IEnumerable<AssociationReasonCode> reasons)
        => reasons
            .Distinct()
            .OrderBy(static reason => ReasonPrecedence(reason))
            .ToArray();

    private static int ReasonPrecedence(AssociationReasonCode reason)
        => reason switch
        {
            AssociationReasonCode.ExplicitProjectIdentifierMatched => 0,
            AssociationReasonCode.MailboxRoutingRuleMatched => 1,
            AssociationReasonCode.ConversationThreadMatched => 2,
            AssociationReasonCode.RequiredEvidencePresent => 3,
            AssociationReasonCode.MissingRequiredEvidence => 4,
            AssociationReasonCode.MultipleAuthorizedCandidates => 5,
            AssociationReasonCode.NoAuthorizedCandidate => 6,
            AssociationReasonCode.ConflictingDeterministicEvidence => 7,
            AssociationReasonCode.AuthorizationEvidenceUnavailable => 8,
            AssociationReasonCode.UnauthorizedCandidateSuppressed => 9,
            AssociationReasonCode.ScorerError => 10,
            AssociationReasonCode.ExternalSenderStrictReview => 11,
            AssociationReasonCode.ExternalSenderParanoidFailClosed => 12,
            AssociationReasonCode.AuthenticityStrictReview => 13,
            AssociationReasonCode.AuthenticityParanoidFailClosed => 14,
            AssociationReasonCode.AuthenticityStrictnessPolicyUnavailable => 15,
            AssociationReasonCode.AuthenticityStrictnessPolicyInvalid => 16,
            AssociationReasonCode.CorrectionLearnedSignalApplied => 17,
            AssociationReasonCode.CorrectionLearnedSignalDisabled => 18,
            AssociationReasonCode.CorrectionLearnedSignalStale => 19,
            AssociationReasonCode.CorrectionLearnedSignalUnauthorized => 20,
            AssociationReasonCode.CorrectionLearnedSignalUncalibrated => 21,
            AssociationReasonCode.CorrectionLearnedSignalUnexplained => 22,
            AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict => 23,
            _ => 100,
        };

    private sealed record StrictnessEvaluation(
        MailboxAuthenticityStrictnessPolicySnapshot Policy,
        AssociationReasonCode? Reason);
}
