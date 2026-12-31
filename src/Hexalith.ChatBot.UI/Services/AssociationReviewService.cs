using System.Reflection;
using System.Runtime.Serialization;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.UI.Design;
using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.State.AssociationReview;

using GeneratedAssociationCandidate = Hexalith.ChatBot.Client.Generated.AssociationCandidate;
using GeneratedAssociationEvidenceReference = Hexalith.ChatBot.Client.Generated.AssociationEvidenceReference;
using GeneratedAssociationLearnedSignalProvenance = Hexalith.ChatBot.Client.Generated.AssociationLearnedSignalProvenance;
using ContractAssociationDecisionKind = Hexalith.ChatBot.Contracts.Enums.AssociationDecisionKind;
using ContractAssociationCorrectionKind = Hexalith.ChatBot.Contracts.Enums.AssociationCorrectionKind;
using ContractAssociateEmailToProject = Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject;
using ContractCorrectEmailProjectAssociation = Hexalith.ChatBot.Contracts.Commands.CorrectEmailProjectAssociation;
using ContractRejectEmailProjectAssociation = Hexalith.ChatBot.Contracts.Commands.RejectEmailProjectAssociation;
using ContractDeferEmailProjectAssociation = Hexalith.ChatBot.Contracts.Commands.DeferEmailProjectAssociation;
using Commands = Hexalith.ChatBot.Contracts.Commands;
using Queries = Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.UI.Services;

/// <summary>
/// UI-owned read service for the S2 association review surface. It reads metadata-only routing status through
/// <see cref="IChatBotClient"/> and maps generated contract DTOs into display view models without touching
/// Server projections, stores, DAPR, or EventStore internals.
/// </summary>
public sealed class AssociationReviewService(IChatBotClient client, ChatBotUiTextLocalizer uiText)
{
    /// <summary>Maximum length of a decision note or correction rationale, after normalization.</summary>
    public const int MaximumNoteLength = AssociationNotePolicy.MaximumLength;

    private readonly IChatBotClient _client = client ?? throw new ArgumentNullException(nameof(client));
    private readonly ChatBotUiTextLocalizer _uiText = uiText ?? throw new ArgumentNullException(nameof(uiText));

    public Task<AssociationReviewModel> GetAssociationReviewAsync(
        string associationId,
        CancellationToken cancellationToken = default)
        => GetAssociationReviewAsync(associationId, intakeId: null, cancellationToken);

    public async Task<AssociationReviewModel> GetAssociationReviewAsync(
        string associationId,
        string? intakeId,
        CancellationToken cancellationToken = default)
    {
        AssociationRoutingStatus status = await _client
            .GetAssociationRoutingStatusAsync(associationId, intakeId: intakeId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        AssociationCandidateModel[] candidates = status.Candidates
            .OrderBy(static candidate => candidate.Rank)
            .Select(candidate => MapCandidate(candidate, status.DetectedAt))
            .ToArray();
        AssociationEvidenceModel[] evidence = status.EvidenceRefs
            .Select(item => MapEvidence(item, status.DetectedAt))
            .ToArray();
        Queries.AssociationCorrectionProgress? progress = MapCorrectionProgress(status);

        return new AssociationReviewModel(
            status.AssociationId,
            status.IntakeId,
            status.SourceMailboxId,
            status.SourceConversationId,
            status.SourceThreadId,
            WireValue(status.LifecycleState),
            WireValue(status.Outcome),
            WireValue(status.ThresholdBand),
            status.ConfidenceScore,
            status.ReasonCodes.Select(WireValue).ToArray(),
            candidates,
            evidence,
            status.DisabledActionReasonCodes.ToArray(),
            status.NextActionReasonCodes.Select(WireValue).ToArray(),
            status.ThresholdPolicyVersion,
            status.KernelVersion,
            status.DetectedAt,
            WireValue(status.SourceProvenance),
            WireValue(status.RedactionState),
            WireValue(status.RetentionClass),
            status.SchemaVersion,
            status.SourceVersion,
            status.CorrelationId,
            status.CorrectedProjectId,
            status.PriorProjectId,
            status.PredecessorAssociationId,
            status.SupersedesAssociationId,
            null,
            status.DownstreamImpactStatus,
            status.PropagationStatus,
            status.PropagationProgressNumerator,
            status.PropagationProgressDenominator,
            status.PropagationEstimatedCompletionAtUtc,
            status.IsCorrectedContextStale ?? false,
            status.ResponsibleOwnerRole,
            status.SafeNextAction)
        {
            MailboxAssociationContext = MailboxAssociationReviewStatus.FromRouting(status),
            CurrentProjectId = status.CurrentProjectId,
            CorrectionOperationId = progress is null ? null : status.OperationId,
            CorrectionProgress = progress,
            CorrectionTargetProjectIds = status.CorrectionTargetProjectIds?
                .Where(id => !string.IsNullOrWhiteSpace(id) && id != status.CurrentProjectId)
                .Distinct(StringComparer.Ordinal).ToArray() ?? [],
            DecisionEnvelopeId = status.DecisionEnvelopeId,
            LastDecisionSlotId = status.DecisionSlotId,
            CanResume = status.CanResume == true,
            ScoringPending = status.ScoringPending == true,
            DecisionEvidenceFingerprint = status.DecisionEvidenceFingerprint,
            SupersedingCorrectionId = status.SupersedingCorrectionId,
            SupersedingCorrectionLink = status.SupersedingCorrectionLink,
            SupersededByAssociationId = status.SupersededByAssociationId,
            SuccessorAssociationId = status.SuccessorAssociationId,
            CanReprocess = status.CanReprocess == true,
            RetryCount = status.RetryCount,
            MaxAttempts = status.MaxAttempts,
            RetryProfileVersion = status.RetryProfileVersion,
            FailureReasonCode = status.FailureReasonCode is { } failureCode ? WireValue(failureCode) : null,
            FailureClassification = status.FailureClassification is { } cls ? WireValue(cls) : null,
            OperationalState = status.OperationalState is { } opState ? WireValue(opState) : null,
            RetryEligible = status.RetryEligible,
            ServerIsTerminal = status.IsTerminal,
            RescoredOnResume = status.RescoredOnResume == true,
            PriorOutcome = status.PriorOutcome,
            LearnedSignalEvaluations = MapLearnedSignals(status.LearnedSignalEvaluations),
        };
    }

    // Keep an immutable copy of the authorized read. Legacy store keys and correction actor data never
    // stand in for owner outcomes. A degraded mailbox context cannot carry correction details.
    internal static Queries.AssociationCorrectionProgress? MapCorrectionProgress(AssociationRoutingStatus status)
    {
        if (status.MailboxAssociationContext?.State != Client.Generated.MailboxAssociationContextState.Current ||
            status.LifecycleState is not (Client.Generated.LifecycleState.Correcting or
                Client.Generated.LifecycleState.CorrectionDelayed or Client.Generated.LifecycleState.Corrected) ||
            status.CorrectionProgress is not { } progress)
        {
            return null;
        }

        // NSwag enforces required fields but not the identifier patterns. Refuse the entire read
        // instead of rendering a raw owner resource or silently dropping an obligation.
        if (!ChatBotIdentity.IsValidUlid(status.OperationId) || !ChatBotIdentity.IsValidUlid(status.CorrelationId))
        {
            throw new InvalidDataException("Invalid correction progress reference.");
        }

        return MapCorrectionProgressRecord(progress);
    }

    internal static IReadOnlyList<Queries.AssociationCorrectionHistoryEntry> MapCorrectionHistory(
        AssociationRoutingStatus status)
    {
        if (status.MailboxAssociationContext?.State != Client.Generated.MailboxAssociationContextState.Current ||
            status.CorrectionHistory is not { Count: > 0 } history)
        {
            return [];
        }

        List<Queries.AssociationCorrectionHistoryEntry> mapped = [];
        foreach (Client.Generated.AssociationCorrectionHistoryEntry entry in history)
        {
            if (entry is null || entry.Progress is null)
            {
                continue;
            }

            if (!ChatBotIdentity.IsValidUlid(entry.OperationId) || !ChatBotIdentity.IsValidUlid(entry.CorrelationId))
            {
                throw new InvalidDataException("Invalid correction history reference.");
            }

            mapped.Add(new Queries.AssociationCorrectionHistoryEntry(
                entry.AssociationId,
                entry.CorrectionId,
                entry.PriorProjectId,
                entry.CorrectedProjectId,
                entry.OperationId,
                entry.CorrelationId,
                entry.EstimatedCompletionAtUtc,
                MapCorrectionProgressRecord(entry.Progress)));
        }

        return mapped;
    }

    private static Queries.AssociationCorrectionProgress MapCorrectionProgressRecord(
        Client.Generated.AssociationCorrectionProgress progress)
    {
        if (progress.Items.Count == 0 || progress.Items.Any(item => item is null || !OpaqueId(item.ItemId)) ||
            progress.Incidents.Any(incident => incident is null || !OpaqueId(incident.IncidentId)))
        {
            throw new InvalidDataException("Invalid correction progress reference.");
        }

        return new(progress.SourceVersion, progress.StartedAtUtc,
            [.. progress.Items.Select(item => new Queries.AssociationCorrectionItem(
                item.ItemId, item.Kind, item.Owner, item.SourceVersion, item.RequiredOutcome, item.State,
                [.. item.Attempts.Select(attempt => new Queries.AssociationCorrectionAttempt(
                    attempt.Revision, attempt.StartedAtUtc, attempt.CompletedAtUtc,
                    attempt.OldSourceVersion, attempt.NewSourceVersion, attempt.Outcome))]))],
            [.. progress.Incidents.Select(incident => new Queries.AssociationCorrectionIncident(
                incident.IncidentId, incident.Severity, incident.Revision, incident.DelayedAtUtc,
                incident.ResponsibleOwnerRole, incident.SafeNextAction))],
            progress.CompletedAtUtc);

        static bool OpaqueId(string id) => id is { Length: 64 } && id.All(char.IsAsciiHexDigitLower);
    }

    /// <summary>Submits a decision that needs no supplementary input.</summary>
    public Task<AssociationDecisionSubmitResult> SubmitDecisionAsync(
        AssociationReviewModel review,
        string decisionCode,
        string? selectedCandidateId,
        string? decisionNote,
        CancellationToken cancellationToken = default)
        => SubmitDecisionAsync(review, decisionCode, selectedCandidateId, decisionNote, new AssociationDecisionInputs(), cancellationToken);

    /// <summary>Submits a confirmed human action with the revision and evidence shown to the reviewer.</summary>
    public async Task<AssociationDecisionSubmitResult> SubmitDecisionAsync(
        AssociationReviewModel review,
        string decisionCode,
        string? selectedCandidateId,
        string? decisionNote,
        AssociationDecisionInputs inputs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(review);
        ArgumentNullException.ThrowIfNull(inputs);
        IChatBotCommand command = BuildDecisionCommand(review, decisionCode, selectedCandidateId, decisionNote, inputs);
        CommandSubmissionResponse accepted = await _client
            .SubmitAsync(command, review.CorrelationId, origin: ChatBotSurfaceOrigin.Ui, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        AssociationReviewModel refreshed = await RefreshAfterAcceptedAsync(review, cancellationToken)
            .ConfigureAwait(false);

        return new AssociationDecisionSubmitResult(
            accepted.CommandId,
            accepted.CorrelationId,
            accepted.TaskId,
            WireValue(accepted.LifecycleState),
            refreshed);
    }

    public async Task<AssociationCorrectionSubmitResult> SubmitCorrectionAsync(
        AssociationReviewModel review,
        string targetProjectId,
        string? correctionRationale,
        CancellationToken cancellationToken = default,
        string? commandId = null)
    {
        ArgumentNullException.ThrowIfNull(review);
        if (string.IsNullOrWhiteSpace(targetProjectId))
        {
            throw new InvalidOperationException("correction-target-required");
        }

        string? normalizedRationale = NormalizeNote(correctionRationale);
        string priorProjectId = CurrentProjectIdForCorrection(review, targetProjectId);
        if (!review.CanCorrect || !review.CorrectionTargetProjectIds.Contains(targetProjectId, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("target-unauthorized");
        }

        string blocked = AssociationReviewActionPolicy.ResolveCorrectionDisabledReasonCode(
            review.CanCorrect, false, true, review.DisabledActionReasonCodes,
            priorProjectId, targetProjectId, null, review.Evidence);
        if (blocked.Length != 0)
        {
            throw new InvalidOperationException(blocked);
        }
        IChatBotCommand command = new ContractCorrectEmailProjectAssociation(
            review.AssociationId,
            review.IntakeId,
            priorProjectId,
            targetProjectId,
            ContractAssociationCorrectionKind.ProjectReassignment,
            normalizedRationale,
            review.AssociationId,
            review.DecisionEvidenceFingerprint!,
            review.SourceVersion,
            "chatbot.association-correction-command.v1")
        {
            DecisionSlotId = review.DecisionSlotId,
            ExpectedRevision = review.ExpectedRevision,
        };
        CommandSubmissionResponse accepted = await _client
            .SubmitWithCommandIdAsync(command, commandId ?? Contracts.Identities.ChatBotCommandId.New().Value,
                review.CorrelationId, origin: ChatBotSurfaceOrigin.Ui, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        AssociationReviewModel refreshed = await RefreshAfterAcceptedAsync(review, cancellationToken)
            .ConfigureAwait(false);

        return new AssociationCorrectionSubmitResult(
            accepted.CommandId,
            accepted.CorrelationId,
            accepted.TaskId,
            WireValue(accepted.LifecycleState),
            refreshed);
    }

    /// <summary>
    /// Re-reads the association after the command was accepted. The command is already durable at this point,
    /// so a failure of this read must not surface as a submission failure - that would invite the reviewer to
    /// retry an operation that already succeeded. The pre-submit snapshot is returned instead, and the
    /// accepted lifecycle carried on the result tells the surface the projection is still catching up.
    /// </summary>
    private async Task<AssociationReviewModel> RefreshAfterAcceptedAsync(
        AssociationReviewModel review,
        CancellationToken cancellationToken)
    {
        try
        {
            string? intakeId = review.LifecycleState == "Received" ? review.IntakeId : null;
            return await GetAssociationReviewAsync(review.AssociationId, intakeId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HexalithChatBotApiException denied) when (denied.StatusCode is 401 or 403)
        {
            // Access was revoked while refreshing. The surface must discard the draft and receipt.
            throw;
        }
        catch (Exception)
        {
            return review;
        }
    }

    private static IChatBotCommand BuildDecisionCommand(
        AssociationReviewModel review,
        string decisionCode,
        string? selectedCandidateId,
        string? decisionNote,
        AssociationDecisionInputs inputs)
    {
        const string schema = "chatbot.association-decision-command.v1";
        AssociationCandidateModel? selected = decisionCode == "choose-candidate"
            ? review.Candidates.SingleOrDefault(candidate => candidate.ProjectId == selectedCandidateId)
            : null;
        if (AssociationReviewActionPolicy.DisabledReason(review, decisionCode, false, selected) is { Length: > 0 } blocked)
        {
            throw new InvalidOperationException(blocked);
        }

        if (!inputs.IsComplete(decisionCode))
        {
            throw new InvalidOperationException("decision-input-required");
        }

        string slot = review.DecisionSlotId;
        long revision = review.ExpectedRevision;
        if (decisionCode == "annotate")
        {
            return new Commands.AddWorkflowResolutionAnnotation(
                review.AssociationId, review.IntakeId, review.DecisionEnvelopeId!, inputs.Reference!, slot, revision, schema);
        }

        string fingerprint = DecisionEvidenceFingerprint(review, selected);
        return decisionCode switch
        {
            "choose-candidate" => new ContractAssociateEmailToProject(
                review.AssociationId, review.IntakeId, selected!.ProjectId, ContractAssociationDecisionKind.Associate,
                NormalizeNote(decisionNote), fingerprint, revision, schema)
                { DecisionSlotId = slot, ExpectedRevision = revision },
            "reject-all" => new ContractRejectEmailProjectAssociation(
                review.AssociationId, review.IntakeId, ContractAssociationDecisionKind.Reject,
                NormalizeNote(decisionNote), fingerprint, revision, schema)
                { DecisionSlotId = slot, ExpectedRevision = revision, Reason = inputs.Reason },
            "defer" => new ContractDeferEmailProjectAssociation(
                review.AssociationId, review.IntakeId, ContractAssociationDecisionKind.Defer,
                NormalizeNote(decisionNote), fingerprint, revision, schema)
                {
                    DecisionSlotId = slot,
                    ExpectedRevision = revision,
                    Reason = inputs.Reason,
                    OwnerId = inputs.OwnerId,
                    RevisitAt = inputs.RevisitAt,
                },
            "resume" => new Commands.ResumeEmailAssociationReview(
                review.AssociationId, review.IntakeId, fingerprint, revision, schema, slot, revision),
            "skip" => new Commands.SkipEmailAssociation(
                review.AssociationId, review.IntakeId, fingerprint, review.SourceVersion, schema, slot, revision, inputs.Reason!, inputs.Reference!),
            "reprocess" => new Commands.ReprocessEmailAssociation(
                review.AssociationId,
                review.LifecycleState == "Skipped" && !string.IsNullOrWhiteSpace(review.SuccessorAssociationId)
                    ? review.SuccessorAssociationId
                    : Contracts.Identities.AssociationWorkflowId.New().Value,
                review.IntakeId,
                fingerprint,
                review.SourceVersion,
                schema,
                review.LastDecisionSlotId ?? AssociationDecisionSlot.ForRound(review.AssociationId, Math.Max(0, review.ExpectedRevision - 1)),
                review.ExpectedRevision,
                inputs.Reason!,
                review.DecisionEnvelopeId!),
            _ => throw new InvalidOperationException("terminal-state"),
        };
    }

    private static string DecisionEvidenceFingerprint(AssociationReviewModel review, AssociationCandidateModel? selected)
    {
        // Confirmation may never borrow evidence from the source or a different candidate.
        string? fingerprint = selected is null
            ? review.DecisionEvidenceFingerprint ?? UsableFingerprint(review.Evidence)
            : UsableFingerprint(selected.Evidence);

        return string.IsNullOrWhiteSpace(fingerprint)
            ? throw new InvalidOperationException("stale-evidence")
            : fingerprint;
    }

    /// <summary>
    /// Returns the first fingerprint whose evidence is actually available. Evidence the surface renders as
    /// stale, redacted, or unauthorized must not be the evidence a durable command is signed with.
    /// </summary>
    private static string? UsableFingerprint(IReadOnlyList<AssociationEvidenceModel> evidence)
        => evidence
            .FirstOrDefault(item => item.State is ChatBotEvidenceState.Available
                && !string.IsNullOrWhiteSpace(item.Fingerprint)
                && !string.Equals(item.FreshnessState, "stale", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(item.FreshnessState, "expired", StringComparison.OrdinalIgnoreCase))
            ?.Fingerprint;

    private static string CurrentProjectIdForCorrection(AssociationReviewModel review, string targetProjectId)
    {
        // Only the server may say what the association previously pointed at. Guessing "any candidate that is
        // not the target" would write an assertion into the audit trail that never happened.
        string? currentProjectId = review.CurrentProjectId;

        if (string.IsNullOrWhiteSpace(currentProjectId))
        {
            throw new InvalidOperationException("correction-source-required");
        }

        // Re-correcting to the project the association already points at is not a correction.
        return string.Equals(currentProjectId, targetProjectId, StringComparison.Ordinal)
            ? throw new InvalidOperationException("correction-target-unchanged")
            : currentProjectId;
    }

    private static string? NormalizeNote(string? note)
    {
        if (AssociationNotePolicy.TryNormalize(note, out string? sanitized, out bool tooLong))
        {
            return sanitized;
        }

        throw new InvalidOperationException(tooLong ? "association-review-note-too-long" : "association-review-note-invalid");
    }

    private AssociationCandidateModel MapCandidate(GeneratedAssociationCandidate candidate, DateTimeOffset detectedAt)
    {
        AssociationEvidenceModel[] evidence = candidate.EvidenceRefs
            .Select(item => MapEvidence(item, detectedAt))
            .ToArray();

        AssociationLearnedSignalModel[] learnedSignals = candidate.ConfidenceInputs?
            .Where(static input => input?.LearnedProvenance is not null)
            .Select(static input => MapLearnedSignal(input.LearnedProvenance!))
            .ToArray() ?? [];

        return new AssociationCandidateModel(
            candidate.ProjectId,
            string.IsNullOrWhiteSpace(candidate.DisplayName)
                ? _uiText.Get(
                    ChatBotUiTextKey.AssociationReviewCandidateFallbackLabelTemplate,
                    candidate.Rank.ToString(System.Globalization.CultureInfo.CurrentCulture))
                : candidate.DisplayName,
            candidate.ConfidenceScore,
            candidate.Rank,
            candidate.ReasonCodes.Select(WireValue).ToArray(),
            evidence,
            candidate.RequiredEvidenceComplete)
        {
            LearnedSignals = learnedSignals,
        };
    }

    internal static AssociationLearnedSignalModel[] MapLearnedSignals(
        IEnumerable<GeneratedAssociationLearnedSignalProvenance>? evaluations)
        => evaluations is null
            ? []
            : evaluations
                .Where(static item => item is not null)
                .Select(MapLearnedSignal)
                .ToArray();

    internal static AssociationLearnedSignalModel MapLearnedSignal(GeneratedAssociationLearnedSignalProvenance provenance)
        => new(
            provenance.DatasetVersion,
            provenance.SourceCorrectionId,
            provenance.SourceAssociationId,
            provenance.PolicySnapshotVersion,
            provenance.FeatureKind,
            provenance.WeightClass,
            provenance.RawWeight,
            provenance.AppliedContribution,
            string.IsNullOrWhiteSpace(provenance.CalibrationRunReference) ? null : provenance.CalibrationRunReference,
            WireValue(provenance.RedactionState),
            WireValue(provenance.ReasonCode));

    private AssociationEvidenceModel MapEvidence(GeneratedAssociationEvidenceReference evidence, DateTimeOffset detectedAt)
    {
        (ChatBotEvidenceState state, string freshnessState, bool isRestricted) = ResolveEvidenceMetadata(evidence);
        string unavailableReason = state is ChatBotEvidenceState.Available
            ? string.Empty
            : isRestricted
                ? _uiText[ChatBotUiTextKey.AssociationReviewEvidenceRestricted]
                : _uiText[ChatBotUiTextKey.AssociationReviewDisabledReasonEvidenceExpired];

        return new AssociationEvidenceModel(
            evidence.EvidenceReference,
            evidence.EvidenceFingerprint,
            evidence.EvidenceKind,
            state,
            unavailableReason)
        {
            FreshnessState = freshnessState,
            ObservedAtUtc = isRestricted ? null : (evidence.ObservedAt ?? detectedAt),
            ExpiresAtUtc = isRestricted ? null : evidence.ExpiresAt,
            IsRestricted = isRestricted,
        };
    }

    private static (ChatBotEvidenceState State, string FreshnessState, bool IsRestricted) ResolveEvidenceMetadata(
        GeneratedAssociationEvidenceReference evidence)
    {
        if ((evidence.VisibilityState is { } visibility && !Enum.IsDefined(visibility))
            || (evidence.RedactionState is { } redaction && !Enum.IsDefined(redaction))
            || (evidence.FreshnessState is { } freshness && !Enum.IsDefined(freshness)))
        {
            return (ChatBotEvidenceState.Unavailable, "unavailable", true);
        }

        // Honor the server's authoritative structured states first and fail closed. The routing-status
        // contract stamps explicit visibility/redaction/freshness states (for example excluded candidates
        // are emitted as redacted); relying only on keyword sniffing would render the reference whenever the
        // evidence kind/reference text happens to omit a magic word.
        if (evidence.VisibilityState is AssociationEvidenceReferenceVisibilityState.Redacted
            || evidence.RedactionState is AssociationEvidenceReferenceRedactionState.Redacted)
        {
            return (ChatBotEvidenceState.Redacted, "unavailable", true);
        }

        if (evidence.VisibilityState is AssociationEvidenceReferenceVisibilityState.Unavailable
            || evidence.RedactionState is AssociationEvidenceReferenceRedactionState.Unavailable
            || evidence.FreshnessState is AssociationEvidenceReferenceFreshnessState.Unavailable)
        {
            return (ChatBotEvidenceState.Unavailable, "unavailable", true);
        }

        if (evidence.FreshnessState is AssociationEvidenceReferenceFreshnessState.Expired)
        {
            return (ChatBotEvidenceState.Unavailable, "expired", false);
        }

        if (evidence.FreshnessState is AssociationEvidenceReferenceFreshnessState.Stale)
        {
            return (ChatBotEvidenceState.Unavailable, "stale", false);
        }

        // Candidate references may omit these optional labels. Preserve that contract's default;
        // reference names and kinds carry no visibility or freshness authority.
        return (ChatBotEvidenceState.Available, "fresh", false);
    }

    /// <summary>
    /// Resolves an enum's wire value. A value the generated client does not define means the server is ahead
    /// of this client; returning its numeric ordinal would put a bare number on screen and silently make every
    /// lifecycle comparison false, so it fails closed instead. Cached because this runs once per lifecycle,
    /// outcome, threshold band, and per reason code on every load and every post-submit refresh.
    /// </summary>
    private static string WireValue<T>(T value)
        where T : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new InvalidOperationException("unsupported-wire-value");
        }

        return WireValueCache<T>.Values.TryGetValue(value, out string? wire) ? wire : value.ToString();
    }

    private static class WireValueCache<T>
        where T : struct, Enum
    {
        public static readonly IReadOnlyDictionary<T, string> Values = Enum
            .GetValues<T>()
            .Distinct()
            .ToDictionary(
                static item => item,
                static item => typeof(T)
                    .GetField(item.ToString())
                    ?.GetCustomAttribute<EnumMemberAttribute>()
                    ?.Value
                    ?? item.ToString());
    }
}
