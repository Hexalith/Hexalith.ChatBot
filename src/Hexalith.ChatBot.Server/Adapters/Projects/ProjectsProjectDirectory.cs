using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Scoring;

using Generated = Hexalith.Projects.Client.Generated;

namespace Hexalith.ChatBot.Server.Adapters.Projects;

/// <summary>Binds Projects owner responses to exact tenant-scoped claims from the scoring request.</summary>
internal sealed class ProjectsProjectDirectory(Generated.IClient projects, string? ownerTenantId = null) : IProjectDirectory
{
    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<string>> ListCorrectionTargetsAsync(
        string tenantId, string correlationId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ownerTenantId) || ownerTenantId != tenantId)
        {
            return [];
        }

        // Projects v1 requires audited inspection even when we only return the IDs.
        Generated.ProjectListResponse list = await projects.ListProjectsAsync(
            Generated.Lifecycle.Active, correlationId, null, inspectDescriptiveMetadata: true, cancellationToken).ConfigureAwait(false);
        if (list is not { Items: not null, Freshness: { Stale: false, TrustState: Generated.ProjectionTrustState.Trusted } })
        {
            return [];
        }

        return [.. list.Items.Where(project => project is
            {
                LifecycleState: Generated.ProjectLifecycleState.Active,
                Freshness: { Stale: false, TrustState: Generated.ProjectionTrustState.Trusted },
            } && AssociationScoringInput.IsTenantProject(project.ProjectId, tenantId))
            .Select(static project => project.ProjectId)
            .Distinct(StringComparer.Ordinal)];
    }

    public async ValueTask<ProjectDirectoryAssociationResult> FindAuthorizedCandidatesAsync(
        ProjectDirectoryAssociationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (ownerTenantId is not null && request.TenantId != ownerTenantId)
        {
            return ProjectDirectoryAssociationResult.Unavailable();
        }

        IGrouping<string, AssociationDeterministicSignal>[] claimed = [.. AssociationScoringInput.OrderSignals(request.Signals
            .OfType<AssociationDeterministicSignal>()
            .Where(AssociationScoringInput.IsM0Signal)
            .Where(signal => AssociationScoringInput.IsTenantProject(signal.ProjectId, request.TenantId))
            .Where(AssociationScoringInput.IsWellFormed)
            .Distinct())
            .GroupBy(static signal => signal.ProjectId, StringComparer.Ordinal)];

        try
        {
            Generated.ProjectResolution? conversation = null;
            if ((request.CheckConversationAmbiguity || claimed.SelectMany(static group => group).Any(IsConversationSignal)) &&
                !string.IsNullOrWhiteSpace(request.SourceConversationId))
            {
                conversation = await projects.ResolveProjectFromConversationAsync(
                    request.SourceConversationId, includeArchived: false, request.CorrelationId, null, cancellationToken)
                    .ConfigureAwait(false);
            }

            var candidates = new List<ProjectAssociationCandidateEvidence>();
            var exclusions = new List<AssociationExclusion>();
            foreach (IGrouping<string, AssociationDeterministicSignal> group in claimed)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string projectId = group.Key;
                AssociationDeterministicSignal[] direct = [.. group.Where(static signal => !IsConversationSignal(signal))];
                string? displayName = null;
                if (direct.Length > 0)
                {
                    Generated.Project? project = await ReadExactProjectAsync(projectId, request.CorrelationId, cancellationToken).ConfigureAwait(false);
                    if (project?.LifecycleState == Generated.ProjectLifecycleState.Archived)
                    {
                        exclusions.Add(Exclusion(direct[0], AssociationExclusionState.Archived, AssociationReasonCode.NoAuthorizedCandidate));
                        continue;
                    }

                    if (project is { LifecycleState: Generated.ProjectLifecycleState.Active, Freshness: null or { TrustState: Generated.ProjectionTrustState.Unavailable } })
                    {
                        return ProjectDirectoryAssociationResult.Unavailable();
                    }

                    if (project?.Freshness is { Stale: true } or { TrustState: Generated.ProjectionTrustState.Stale })
                    {
                        exclusions.Add(Exclusion(direct[0], AssociationExclusionState.Stale, AssociationReasonCode.AuthorizationEvidenceUnavailable));
                        continue;
                    }

                    if (project is not { LifecycleState: Generated.ProjectLifecycleState.Active,
                        Freshness: { Stale: false, TrustState: Generated.ProjectionTrustState.Trusted } })
                    {
                        continue;
                    }

                    displayName = NormalizeDisplayName(project.Name);
                }

                AssociationDeterministicSignal[] thread = [.. group.Where(IsConversationSignal)];
                if (thread.Length > 0 && conversation is { Candidates: not null, Excluded: not null })
                {
                    Generated.ResolutionExclusionReferenceState[] blocked = [.. conversation.Excluded
                        .Where(exclusion => exclusion is not null && exclusion.ProjectId == projectId &&
                            exclusion.ReferenceState != Generated.ResolutionExclusionReferenceState.Included)
                        .Select(static exclusion => exclusion.ReferenceState).Distinct()];
                    string?[] names = [.. conversation.Candidates
                        .Where(candidate => candidate is not null && candidate.ProjectId == projectId &&
                            candidate.ReasonCodes?.Contains(Generated.ReasonCodes.ConversationLinked) == true)
                        .Select(static candidate => NormalizeDisplayName(candidate.DisplayName)).Distinct(StringComparer.Ordinal).Take(2)];

                    bool conflictingOutcome = conversation.Result == Generated.ResolutionResult.NoMatch && names.Length > 0;
                    if (!conflictingOutcome && blocked.Length == 0 && names.Length > 0)
                    {
                        candidates.Add(new ProjectAssociationCandidateEvidence(projectId, displayName ?? (names is [var name] ? name : null), [.. group]));
                        continue;
                    }

                    if (conflictingOutcome || blocked.Contains(Generated.ResolutionExclusionReferenceState.Conflict))
                    {
                        exclusions.Add(Exclusion(thread[0], AssociationExclusionState.Conflict, AssociationReasonCode.ConflictingDeterministicEvidence));
                    }
                    else if (blocked.Contains(Generated.ResolutionExclusionReferenceState.Unavailable))
                    {
                        return ProjectDirectoryAssociationResult.Unavailable();
                    }
                    else if (blocked.Contains(Generated.ResolutionExclusionReferenceState.Stale))
                    {
                        exclusions.Add(Exclusion(thread[0], AssociationExclusionState.Stale, AssociationReasonCode.AuthorizationEvidenceUnavailable));
                    }
                    else if (direct.Length == 0 && blocked is [var exclusionState] &&
                        MapVerifiedExclusion(exclusionState) is { } mapped)
                    {
                        exclusions.Add(Exclusion(thread[0], mapped.State, mapped.Reason));
                    }
                }

                if (direct.Length > 0)
                {
                    candidates.Add(new ProjectAssociationCandidateEvidence(projectId, displayName, direct));
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            // The owner disposition remains authoritative even when only one of its rows is in the caller's scope.
            // A malformed SingleCandidate response (missing/multiple candidates or blank ProjectId) is owner-ambiguous.
            bool malformedSingleCandidate = conversation?.Result == Generated.ResolutionResult.SingleCandidate &&
                (conversation.Candidates is not { Count: 1 } ||
                 conversation.Candidates.Single() is not { ProjectId: { } linked } ||
                 string.IsNullOrWhiteSpace(linked));
            bool ownerAmbiguous = conversation?.Result == Generated.ResolutionResult.MultipleCandidates || malformedSingleCandidate;
            return new ProjectDirectoryAssociationResult(true, candidates, exclusions, ownerAmbiguous ||
                request.CheckConversationAmbiguity && conversation?.Result == Generated.ResolutionResult.SingleCandidate &&
                    !malformedSingleCandidate &&
                    candidates.Any(candidate => candidate.ProjectId != conversation.Candidates!.Single().ProjectId), ownerAmbiguous);
        }
        catch (Exception ex) when (ex is Generated.HexalithProjectsApiException or HttpRequestException or
            OperationCanceledException or InvalidOperationException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ProjectDirectoryAssociationResult.Unavailable();
        }
    }

    private async ValueTask<Generated.Project?> ReadExactProjectAsync(
        string projectId, string correlationId, CancellationToken cancellationToken)
    {
        try
        {
            Generated.Project? project = await projects.GetProjectAsync(
                projectId, correlationId, null, inspectDescriptiveMetadata: true, cancellationToken)
                .ConfigureAwait(false);
            return project?.ProjectId == projectId ? project : null;
        }
        catch (Generated.HexalithProjectsApiException api) when (api.StatusCode is 401 or 403 or 404 or 410)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static bool IsConversationSignal(AssociationDeterministicSignal signal)
        => signal.SignalClass == AssociationSignalClass.ConversationThreadIdentifier;

    private static AssociationExclusion Exclusion(
        AssociationDeterministicSignal evidence, AssociationExclusionState state, AssociationReasonCode reason)
        => new(evidence.ProjectId, state, reason, evidence.EvidenceReference, evidence.EvidenceFingerprint);

    private static string? NormalizeDisplayName(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value;

    private static (AssociationExclusionState State, AssociationReasonCode Reason)? MapVerifiedExclusion(
        Generated.ResolutionExclusionReferenceState state)
        => state switch
        {
            Generated.ResolutionExclusionReferenceState.Archived => (AssociationExclusionState.Archived, AssociationReasonCode.NoAuthorizedCandidate),
            Generated.ResolutionExclusionReferenceState.Ambiguous => (AssociationExclusionState.Ambiguous, AssociationReasonCode.MultipleAuthorizedCandidates),
            _ => null,
        };
}
