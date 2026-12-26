using System.Security.Cryptography;
using System.Text;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;

namespace Hexalith.ChatBot.Server.Gateway.Stages;

internal sealed class AssociationScoringOrchestrator(
    IProjectDirectory projectDirectory,
    ISystemClock clock,
    IChatBotMetrics? metrics = null,
    MailboxAssociationContextReader? mailboxContext = null,
    ChatBotRequestAuthorizer? authorizer = null,
    TimeProvider? timeProvider = null,
    AssociationPolicyResolver? policyResolver = null,
    ICorrectionLearnedSignalStore? learnedSignalStore = null,
    IAssociationCalibrationSource? calibrationSource = null) : IAssociationScoringOrchestrator
{
    private const string Operation = nameof(ScoreMailboxMessageAssociation);
    private const double M0VerifiedSignalWeight = 0.90;
    private const string PolicyUnavailable = "association-policy-unavailable";
    private static readonly AssociationThresholdPolicySnapshot _unavailableThresholds =
        AssociationThresholdPolicySnapshot.DefaultM0 with { PolicyVersion = PolicyUnavailable };
    private static readonly TimeSpan ScoringBudget = TimeSpan.FromSeconds(10);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;

    public async ValueTask<ScoreMailboxMessageAssociation> ScoreAsync(
        ScoreMailboxMessageAssociation command,
        ChatBotGatewayContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(context);

        // Story 8.2: association-scoring latency (operation-class `association`), full orchestration duration.
        long startTimestamp = _timeProvider.GetTimestamp();
        cancellationToken.ThrowIfCancellationRequested();
        using var timeout = new CancellationTokenSource(ScoringBudget, _timeProvider);
        using var lookup = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        CancellationToken token = lookup.Token;
        AssociationScoringPreparation progress = new(null, null, [], string.Empty);
        bool verifyAtDispatch = false;
        try
        {
            // Bound even synchronous adapters and adapters that ignore their cancellation token.
            Task<ScoreMailboxMessageAssociation> work = Task.Run(async () => await ScoreCoreAsync(
                command, context, snapshot => Volatile.Write(ref progress, snapshot), startTimestamp, token).ConfigureAwait(false), token);
            ScoreMailboxMessageAssociation scored;
            try
            {
                scored = await work.WaitAsync(token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not (ChatBotAuthorityLapsedException or MailboxAssociationContextUnavailableException)
                || timeout.IsCancellationRequested)
            {
                _ = work.ContinueWith(static failed => _ = failed.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                cancellationToken.ThrowIfCancellationRequested();
                scored = Review(command, context, Volatile.Read(ref progress), clock.UtcNow, pending: timeout.IsCancellationRequested);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (context.Actor.Principal is not ChatBotAuthorityPrincipal principal || !principal.IsCurrent(clock.UtcNow))
            {
                throw new ChatBotAuthorityLapsedException();
            }

            AssociationScoringPreparation observed = Volatile.Read(ref progress);
            if (timeout.IsCancellationRequested || _timeProvider.GetElapsedTime(startTimestamp) >= ScoringBudget)
            {
                scored = Review(command, context, observed, clock.UtcNow, pending: true);
            }

            verifyAtDispatch = scored.Result?.Outcome == AssociationScoringOutcome.AutoAssociated && observed.VerifyOwnerAsync is not null;
            context.ScoringPreparation = observed with
            {
                ScoreDigest = AssociationRoutingAudit.Digest(scored),
                VerifyOwnerAsync = verifyAtDispatch ? observed.VerifyOwnerAsync : null,
            };
            return scored;
        }
        finally
        {
            if (!verifyAtDispatch)
            {
                _metrics.RecordAssociationLatency(context.TenantBinding.TenantId, _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds);
            }
        }
    }

    internal static ScoreMailboxMessageAssociation Review(ScoreMailboxMessageAssociation command,
        ChatBotGatewayContext context, AssociationScoringPreparation preparation, DateTimeOffset detectedAt, bool pending)
    {
        MailboxAssociationContextView? source = preparation.Source;
        AssociationThresholdPolicySnapshot thresholds = preparation.Policy?.Thresholds ?? _unavailableThresholds;
        AssociationScoringResult result = DeterministicAssociationScorer.Score(new AssociationScoringInput(
            command.AssociationId, command.IntakeId, source?.MailboxId ?? "redacted", source?.ConversationId ?? "redacted",
            source?.ThreadId, [], [], [], thresholds, detectedAt, context.Submission.CorrelationId,
            RequiredEvidence: [], PreparationFailure: pending ? AssociationReasonCode.AuthorizationEvidenceUnavailable
                : AssociationReasonCode.ScorerError)).Result;
        return command with
        {
            SourceMailboxId = result.SourceMailboxId,
            SourceConversationId = result.SourceConversationId,
            SourceThreadId = result.SourceThreadId,
            ThresholdPolicy = thresholds,
            DeterministicSignals = [],
            Candidates = [],
            Exclusions = [],
            Result = result with { RoutingReason = pending ? AssociationRoutingAudit.PendingReason : "scorer-error" },
            ScoringKernelVersion = result.KernelVersion,
            ExternalSender = null,
            StrictnessPolicy = result.StrictnessPolicy,
            Authenticity = null,
        };
    }

    private async ValueTask<ScoreMailboxMessageAssociation> ScoreCoreAsync(
        ScoreMailboxMessageAssociation command,
        ChatBotGatewayContext context,
        Action<AssociationScoringPreparation> report,
        long startTimestamp,
        CancellationToken cancellationToken)
    {
        string tenant = context.TenantBinding.TenantId;
        if (context.Actor.Principal is not ChatBotAuthorityPrincipal authority || authority.Context.TenantId != tenant ||
            authority.Context.SubjectId != context.Actor.ActorId || authorizer is null ||
            !authority.ReceiptScope.Any(scope => scope.Owner == "ChatBot" && scope.Authority == "operation" &&
                scope.Operation == Operation && scope.ResourceId == command.AssociationId && scope.TenantId == tenant &&
                scope.PrincipalId == authority.Context.SubjectId && scope.ActorClass == authority.Context.ActorClass &&
                scope.Origin == authority.Context.Origin && scope.RequireCurrent) ||
            !MailboxAssociationProjectionBinding.IsIntakeId(command.IntakeId) ||
            !await authorizer.HasOperationResourceAuthoritiesAsync(authority, [command.IntakeId], Operation,
                cancellationToken).ConfigureAwait(false))
        {
            // Association authority is not intake authority, and denial must not disclose whether the intake exists.
            throw new MailboxAssociationContextUnavailableException(null);
        }

        (MailboxAssociationContextStatus? status, MailboxAssociationScoringCapture? capture) = mailboxContext is null
            ? default : await mailboxContext.ReadScoringAsync(tenant, command.IntakeId, context.Submission.CorrelationId, cancellationToken).ConfigureAwait(false);
        if (capture is not { Context: var source } || source.MailboxId != command.SourceMailboxId || source.ConversationId != command.SourceConversationId ||
            source.ThreadId != command.SourceThreadId)
        {
            if (capture is not null)
            {
                // A caller-selected conflicting locator is not a trusted association-to-intake link.
                status = null;
            }

            MailboxAssociationContextStatus? authorized = await AuthorizeFailureDetailsAsync(context, command.IntakeId, status, cancellationToken).ConfigureAwait(false);
            throw new MailboxAssociationContextUnavailableException(authorized);
        }

        if (!authority.IsCurrent(clock.UtcNow))
        {
            throw new ChatBotAuthorityLapsedException();
        }

        report(new(source, null, [], string.Empty));
        EffectiveAssociationPolicy? effective = policyResolver is null ? null :
            await policyResolver.ResolveAsync(tenant, cancellationToken).ConfigureAwait(false);
        report(new(source, effective, [], string.Empty));

        cancellationToken.ThrowIfCancellationRequested();
        if (!authority.IsCurrent(clock.UtcNow))
        {
            throw new ChatBotAuthorityLapsedException();
        }

        AssociationThresholdPolicySnapshot thresholds = effective?.Thresholds ?? _unavailableThresholds;
        AssociationDeterministicSignal[] scoped = [.. (command.DeterministicSignals ?? [])
            .OfType<AssociationDeterministicSignal>()
            .Where(signal => AssociationScoringInput.IsTenantProject(signal.ProjectId, tenant) && authority.HasProject(signal.ProjectId))];
        bool malformed = command.DeterministicSignals is null || command.DeterministicSignals.Any(static signal => signal is null ||
                (AssociationScoringInput.IsM0Signal(signal) && string.IsNullOrWhiteSpace(signal.ProjectId))) ||
            scoped.Any(static signal => !Enum.IsDefined(signal.SignalClass));

        MailboxRoutingRule[] matchedRules = effective is null ? [] : [.. effective.Rules.Where(rule => MatchesSource(rule, effective.RuleBindings, capture))];
        string[] additionalRuleTargets = [.. matchedRules.Select(static rule => rule.TargetRef)
            .Where(project => !authority.HasProject(project)).Distinct(StringComparer.Ordinal)];
        // Count every project the owner would need to re-authorize, including archived
        // exclusions and supplemental rules. Never work around the limit with single probes.
        HashSet<string> routingProjects = authority.ReceiptScope
            .Where(item => item is { Owner: "Projects", Authority: "project" })
            .Select(item => item.ResourceId).ToHashSet(StringComparer.Ordinal);
        routingProjects.UnionWith(additionalRuleTargets);
        bool missingProjectScope = routingProjects.Count > AssociationRoutingScope.MaximumProjects ||
            matchedRules.Any(rule => !AssociationScoringInput.IsTenantProject(rule.TargetRef, tenant)) ||
            additionalRuleTargets.Length > 0 && !await authorizer.HasAssociationRuleProjectAuthoritiesAsync(
                authority, additionalRuleTargets, cancellationToken).ConfigureAwait(false);
        report(new(source, effective, missingProjectScope ? [] : additionalRuleTargets, string.Empty));
        AssociationDeterministicSignal[] rules = effective is null || missingProjectScope ? [] : RuleSignals(effective, capture, matchedRules);
        bool unverifiedDirectClaim = scoped.Any(signal => signal.SignalClass == AssociationSignalClass.ExplicitProjectIdentifier ||
            (signal.SignalClass == AssociationSignalClass.MailboxRoutingRule && !rules.Any(rule => rule.ProjectId == signal.ProjectId)));
        AssociationReasonCode? preparationFailure = effective is null || unverifiedDirectClaim || missingProjectScope
            ? AssociationReasonCode.AuthorizationEvidenceUnavailable
            : rules.Length > 1 ? AssociationReasonCode.ConflictingDeterministicEvidence : null;

        AssociationDeterministicSignal[] claims = [];
        ProjectDirectoryAssociationResult directory = new(true, [], []);
        if (effective is not null && !malformed && preparationFailure is null)
        {
            IEnumerable<AssociationDeterministicSignal> threadClaims = scoped
                .Where(static signal => signal.SignalClass == AssociationSignalClass.ConversationThreadIdentifier)
                .Select(static signal => signal.ProjectId).Distinct(StringComparer.Ordinal)
                .Select(project => VerifiedSignal(source, effective, project, AssociationSignalClass.ConversationThreadIdentifier));
            claims = [.. AssociationScoringInput.OrderSignals(rules.Concat(threadClaims))];
            if (claims.Length > 0)
            {
                directory = await projectDirectory.FindAuthorizedCandidatesAsync(
                    new ProjectDirectoryAssociationRequest(tenant, source.ConversationId, source.ThreadId, claims,
                        context.Submission.CorrelationId, CheckConversationAmbiguity: true),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        if (IsMalformed(directory, claims))
        {
            return Review(command, context, new(source, effective, [], string.Empty), clock.UtcNow, pending: false);
        }

        if (HasContradictoryEvidence(directory, claims))
        {
            preparationFailure = AssociationReasonCode.AuthorizationEvidenceUnavailable;
        }

        if (preparationFailure is null && rules.Any(rule => !directory.Candidates.Any(candidate =>
                candidate.ProjectId == rule.ProjectId && candidate.Signals.Contains(rule))))
        {
            preparationFailure = AssociationReasonCode.AuthorizationEvidenceUnavailable;
        }

        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset detectedAt = clock.UtcNow;
        if (!authority.IsCurrent(detectedAt))
        {
            throw new ChatBotAuthorityLapsedException();
        }

        MailboxAuthenticityStrictnessPolicySnapshot? strictness = capture.Authenticity?.StrictnessPolicy is
            { Strictness: MailboxAuthenticityStrictness.Strict or MailboxAuthenticityStrictness.Paranoid } verified ? verified : null;
        AssociationScoringInput input = new(
            command.AssociationId,
            command.IntakeId,
            source.MailboxId,
            source.ConversationId,
            source.ThreadId,
            claims,
            directory.Candidates,
            directory.Exclusions,
            thresholds,
            detectedAt,
            context.Submission.CorrelationId,
            capture.ExternalSender,
            strictness,
            capture.Authenticity,
            directory.IsAvailable,
            malformed,
            effective?.RequiredEvidence ?? [],
            preparationFailure,
            directory.ConversationAmbiguous);
        AssociationScoringComputation computation = DeterministicAssociationScorer.Score(input);
        if (effective is { CorrectionEvidenceEnabled: false } && learnedSignalStore is not null)
        {
            // M0 must not depend on either the existence or the latency of a learned dataset.
            computation = computation with
            {
                Result = computation.Result with
                {
                    LearnedSignalEvaluations = [CorrectionLearnedSignalScorer.DisabledByPolicy(input)],
                },
            };
        }
        else if (effective is { CorrectionEvidenceEnabled: true } && learnedSignalStore is not null)
        {
            var learnedSignals = await learnedSignalStore
                .FindMatchingAsync(tenant, source.MailboxId, source.ThreadId, cancellationToken)
                .ConfigureAwait(false);
            if (learnedSignals.Count > 0)
            {
                HashSet<string> excludedProjects = directory.Exclusions
                    .Select(static exclusion => exclusion.ProjectId)
                    .ToHashSet(StringComparer.Ordinal);
                HashSet<string> verifiedDirectoryProjects = directory.Candidates
                    .Select(static candidate => candidate.ProjectId)
                    .Where(project => !excludedProjects.Contains(project))
                    .ToHashSet(StringComparer.Ordinal);

                string[] candidateLearnedTargets = [.. learnedSignals
                    .Where(static signal => signal is not null && !string.IsNullOrWhiteSpace(signal.TargetProjectId))
                    .Select(static signal => signal.TargetProjectId)
                    .Where(project => AssociationScoringInput.IsTenantProject(project, tenant) && !excludedProjects.Contains(project))
                    .Distinct(StringComparer.Ordinal)];
                routingProjects.UnionWith(computation.Candidates.Select(candidate => candidate.ProjectId));
                routingProjects.UnionWith(computation.Exclusions.Select(exclusion => exclusion.ProjectId));
                routingProjects.UnionWith(candidateLearnedTargets);
                if (routingProjects.Count > AssociationRoutingScope.MaximumProjects)
                {
                    // Truncation could hide a conflict with deterministic evidence and allow an automatic decision.
                    // Preserve all existing fail-closed M0 reasons (scorer error, paranoid external/authenticity blocks,
                    // authorization unavailability, and deterministic conflict).
                    if (!computation.Result.ReasonCodes.Any(static code => code is
                        AssociationReasonCode.ScorerError or
                        AssociationReasonCode.AuthorizationEvidenceUnavailable or
                        AssociationReasonCode.ExternalSenderParanoidFailClosed or
                        AssociationReasonCode.AuthenticityParanoidFailClosed or
                        AssociationReasonCode.ConflictingDeterministicEvidence))
                    {
                        computation = DeterministicAssociationScorer.Score(input with
                        {
                            PreparationFailure = AssociationReasonCode.AuthorizationEvidenceUnavailable,
                        });
                    }
                }
                else
                {
                    string[] additionalLearnedTargets = [.. candidateLearnedTargets
                        .Where(project => !authority.HasProject(project))];
                    HashSet<string> authorizedLearnedTargets = new(StringComparer.Ordinal);
                    if (additionalLearnedTargets.Length > 0)
                    {
                        if (await authorizer.HasAssociationRuleProjectAuthoritiesAsync(
                                authority, additionalLearnedTargets, cancellationToken).ConfigureAwait(false))
                        {
                            authorizedLearnedTargets.UnionWith(additionalLearnedTargets);
                        }
                        else if (additionalLearnedTargets.Length > 1)
                        {
                            foreach (string learnedTarget in additionalLearnedTargets)
                            {
                                if (await authorizer.HasAssociationRuleProjectAuthoritiesAsync(
                                        authority, [learnedTarget], cancellationToken).ConfigureAwait(false))
                                {
                                    authorizedLearnedTargets.Add(learnedTarget);
                                }
                            }
                        }
                    }

                    string[] authorityApprovedLearnedTargets = [.. candidateLearnedTargets
                        .Where(project => authority.HasProject(project) || authorizedLearnedTargets.Contains(project))];
                    string[] unverifiedLearnedTargets = [.. authorityApprovedLearnedTargets
                        .Where(project => !verifiedDirectoryProjects.Contains(project))];
                    HashSet<string> verifiedLearnedTargets = new(StringComparer.Ordinal);
                    if (unverifiedLearnedTargets.Length > 0)
                    {
                        AssociationDeterministicSignal[] learnedProbeSignals = [.. AssociationScoringInput.OrderSignals(
                            unverifiedLearnedTargets.Select(project => VerifiedSignal(
                                source, effective, project, AssociationSignalClass.ExplicitProjectIdentifier)))];
                        ProjectDirectoryAssociationResult learnedDirectory = await projectDirectory
                            .FindAuthorizedCandidatesAsync(
                                new ProjectDirectoryAssociationRequest(
                                    tenant,
                                    source.ConversationId,
                                    source.ThreadId,
                                    learnedProbeSignals,
                                    context.Submission.CorrelationId,
                                    CheckConversationAmbiguity: false),
                                cancellationToken)
                            .ConfigureAwait(false);
                        if (learnedDirectory.IsAvailable && !IsMalformed(learnedDirectory, learnedProbeSignals))
                        {
                            HashSet<string> learnedExcluded = learnedDirectory.Exclusions
                                .Select(static exclusion => exclusion.ProjectId)
                                .ToHashSet(StringComparer.Ordinal);
                            foreach (ProjectAssociationCandidateEvidence candidate in learnedDirectory.Candidates)
                            {
                                if (unverifiedLearnedTargets.Contains(candidate.ProjectId, StringComparer.Ordinal) &&
                                    !learnedExcluded.Contains(candidate.ProjectId))
                                {
                                    verifiedLearnedTargets.Add(candidate.ProjectId);
                                }
                            }
                        }
                    }

                    HashSet<string> authorizedProjects = verifiedDirectoryProjects
                        .Where(project => authority.HasProject(project) ||
                            (!missingProjectScope && additionalRuleTargets.Contains(project, StringComparer.Ordinal)) ||
                            authorizedLearnedTargets.Contains(project))
                        .Concat(verifiedLearnedTargets)
                        .ToHashSet(StringComparer.Ordinal);
                    AssociationCalibrationRun? run = null;
                    if (calibrationSource is not null && thresholds.EvaluationRunReference is { } reference)
                    {
                        try
                        {
                            run = await calibrationSource.ResolveAsync(tenant, reference, cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception) when (!cancellationToken.IsCancellationRequested)
                        {
                            // Without current owner proof M1 is explained as uncalibrated.
                        }
                    }

                    computation = CorrectionLearnedSignalScorer.Apply(
                        computation,
                        input,
                        tenant,
                        correctionEvidenceEnabled: true,
                        learnedSignals,
                        authorizedProjects,
                        clock.UtcNow,
                        effective,
                        run);
                }
            }
        }
        AssociationScoringPreparation prepared = new(source, effective, missingProjectScope ? [] : additionalRuleTargets, string.Empty)
        {
            OwnerConversationAmbiguous = directory.OwnerConversationAmbiguous,
        };
        report(prepared);
        if (computation.Result.Outcome == AssociationScoringOutcome.AutoAssociated)
        {
            string digest = AssociationRoutingAudit.Digest(computation with
            {
                Result = computation.Result with { LearnedSignalEvaluations = null },
            });
            report(prepared with
            {
                VerifyOwnerAsync = async (refresh, token) =>
                {
                    try
                    {
                        return await VerifyOwnerAsync(tenant, input, digest, startTimestamp, refresh, token).ConfigureAwait(false);
                    }
                    finally
                    {
                        _metrics.RecordAssociationLatency(tenant, _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds);
                    }
                },
            });
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!authority.IsCurrent(clock.UtcNow))
        {
            throw new ChatBotAuthorityLapsedException();
        }

        return command with
        {
            ThresholdPolicy = thresholds,
            DeterministicSignals = computation.Signals,
            Candidates = computation.Candidates,
            Exclusions = computation.Exclusions,
            Result = effective is null ? computation.Result with { RoutingReason = PolicyUnavailable } : computation.Result,
            ScoringKernelVersion = computation.Result.KernelVersion,
            ExternalSender = capture.ExternalSender,
            StrictnessPolicy = computation.Result.StrictnessPolicy,
            Authenticity = capture.Authenticity,
        };
    }

    // A null result means the original budget expired. False indicates changed or unavailable owner evidence.
    private async Task<bool?> VerifyOwnerAsync(string tenant, AssociationScoringInput input, string digest,
        long startTimestamp, Func<CancellationToken, Task> refresh, CancellationToken cancellationToken)
    {
        TimeSpan remaining = ScoringBudget - _timeProvider.GetElapsedTime(startTimestamp);
        cancellationToken.ThrowIfCancellationRequested();
        if (remaining <= TimeSpan.Zero) { return null; }
        using var timeout = new CancellationTokenSource(remaining, _timeProvider);
        using var lookup = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        var token = lookup.Token;
        Task<bool> work = Task.Run(async () =>
        {
            var directory = await projectDirectory.FindAuthorizedCandidatesAsync(new ProjectDirectoryAssociationRequest(
                tenant, input.SourceConversationId, input.SourceThreadId, input.Signals,
                input.CorrelationId, CheckConversationAmbiguity: true), token).ConfigureAwait(false);
            if (!directory.IsAvailable || directory.ConversationAmbiguous ||
                IsMalformed(directory, input.Signals) || HasContradictoryEvidence(directory, input.Signals))
            {
                return false;
            }

            var verified = DeterministicAssociationScorer.Score(input with
            {
                AuthorizedCandidates = directory.Candidates,
                Exclusions = directory.Exclusions,
            });
            return AssociationRoutingAudit.Digest(verified) == digest;
        }, token);
        try
        {
            bool verified = await work.WaitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!verified) { return false; }

            // Refresh only after the final directory lookup. Never abandon a task mutating admission evidence.
            await refresh(token).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return timeout.IsCancellationRequested || _timeProvider.GetElapsedTime(startTimestamp) >= ScoringBudget ? null : true;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            _ = work.ContinueWith(static failed => _ = failed.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private static bool IsMalformed(ProjectDirectoryAssociationResult directory,
        IReadOnlyList<AssociationDeterministicSignal> claims)
        => directory.Candidates is null || directory.Exclusions is null ||
            directory.Candidates.Any(candidate => candidate is null ||
                candidate.Signals is null && claims.Any(claim => claim.ProjectId == candidate.ProjectId)) ||
            directory.Exclusions.Any(static exclusion => exclusion is null);

    private static bool HasContradictoryEvidence(ProjectDirectoryAssociationResult directory,
        IReadOnlyList<AssociationDeterministicSignal> claims)
    {
        foreach (AssociationExclusion exclusion in directory.Exclusions)
        {
            if (!claims.Any(claim => claim.ProjectId == exclusion.ProjectId)) { continue; }
            if (exclusion.State is AssociationExclusionState.Unauthorized or AssociationExclusionState.TenantMismatch or
                AssociationExclusionState.Ambiguous || !DeterministicAssociationScorer.IsDisclosableExclusion(exclusion) ||
                !AuditMetadata.IsSafeStableIdentifier(exclusion.EvidenceReference) ||
                !AuditMetadata.IsSafeStableIdentifier(exclusion.EvidenceFingerprint))
            {
                return true;
            }

            // Ignore evidence belonging to a different source. A partial match is inconsistent.
            if (!claims.Any(claim => claim.ProjectId == exclusion.ProjectId &&
                claim.EvidenceReference == exclusion.EvidenceReference && claim.EvidenceFingerprint == exclusion.EvidenceFingerprint))
            {
                if (claims.Any(claim => claim.ProjectId == exclusion.ProjectId &&
                    (claim.EvidenceReference == exclusion.EvidenceReference || claim.EvidenceFingerprint == exclusion.EvidenceFingerprint)))
                {
                    return true;
                }

                continue;
            }

            if (exclusion.State == AssociationExclusionState.Archived &&
                directory.Candidates.Any(candidate => candidate.ProjectId == exclusion.ProjectId && candidate.Signals.Any(claims.Contains)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesSource(MailboxRoutingRule rule, IReadOnlyList<AssociationPolicyApprovedRuleBinding> bindings,
        MailboxAssociationScoringCapture capture)
        => bindings.Any(binding => binding.RoutingRuleId == rule.RoutingRuleId && binding.MailboxId == capture.Context.MailboxId &&
                binding.SourceContext == capture.SourceContext) && rule.SourceContext == (rule.Kind switch
        {
            MailboxRoutingRuleKind.SourceContext => capture.SourceContext,
            MailboxRoutingRuleKind.MailboxSource => capture.Context.MailboxId,
            _ => null,
        });

    private static AssociationDeterministicSignal[] RuleSignals(
        EffectiveAssociationPolicy policy, MailboxAssociationScoringCapture capture, IReadOnlyList<MailboxRoutingRule> rules)
        => [.. rules.GroupBy(static rule => rule.TargetRef, StringComparer.Ordinal)
            .Select(static group => group.OrderBy(static rule => rule.Priority).ThenBy(static rule => rule.RoutingRuleId, StringComparer.Ordinal).First())
            .Select(rule => VerifiedSignal(capture.Context, policy, rule.TargetRef, AssociationSignalClass.MailboxRoutingRule, rule.RoutingRuleId))];

    /// <summary>Derives current admissible mailbox routing-rule signals from the active tenant policy and capture.</summary>
    internal static AssociationDeterministicSignal[] DeriveCurrentRuleSignals(
        EffectiveAssociationPolicy policy, MailboxAssociationScoringCapture capture)
        => RuleSignals(policy, capture, [.. policy.Rules.Where(rule => MatchesSource(rule, policy.RuleBindings, capture))]);

    /// <summary>Regenerates admissible signal identities from the captured owner data and bound policy.</summary>
    internal static bool MatchesCurrentSignals(MailboxAssociationScoringCapture capture, EffectiveAssociationPolicy policy,
        IReadOnlyList<AssociationDeterministicSignal> signals)
    {
        var rules = DeriveCurrentRuleSignals(policy, capture);
        return signals.All(signal => signal.SignalClass switch
        {
            AssociationSignalClass.MailboxRoutingRule => rules.Contains(signal),
            AssociationSignalClass.ConversationThreadIdentifier => signal == VerifiedSignal(
                capture.Context, policy, signal.ProjectId, signal.SignalClass),
            _ => false,
        });
    }

    /// <summary>Builds a directory probe bound to the exact capture and current policy.</summary>
    internal static AssociationDeterministicSignal VerifiedSignal(
        MailboxAssociationContextView source, EffectiveAssociationPolicy policy, string project, AssociationSignalClass signalClass, string? rule = null)
    {
        string payload = $"{source.CaptureDigest}|{policy.Thresholds.PolicyVersion}|{signalClass}|{project}|{rule}";
        string fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
        return new(signalClass, project, $"association-source:{fingerprint}", fingerprint, M0VerifiedSignalWeight,
            policy.RequiredEvidence.Contains(signalClass));
    }

    private async ValueTask<MailboxAssociationContextStatus?> AuthorizeFailureDetailsAsync(ChatBotGatewayContext context,
        string intakeId, MailboxAssociationContextStatus? status, CancellationToken cancellationToken)
    {
        if (status is null || authorizer is null || context.Actor.Principal is not ChatBotAuthorityPrincipal principal ||
            principal.Context.ActorClass != "human" || !principal.IsCurrent(clock.UtcNow))
        {
            return null;
        }

        ChatBotAuthorityDecision consent = await authorizer.AuthorizeAsync(principal.Context, ChatBotReadQueryTypes.MailboxAssociationContext,
            true, new MailboxAssociationContextQuery(intakeId), cancellationToken).ConfigureAwait(false);
        if (consent.Principal is not { } intakePrincipal || !intakePrincipal.IsCurrent(clock.UtcNow)) { return null; }
        principal.RetainValidatedPrincipal(intakePrincipal);
        return principal.IsCurrent(clock.UtcNow) ? status : null;
    }
}
