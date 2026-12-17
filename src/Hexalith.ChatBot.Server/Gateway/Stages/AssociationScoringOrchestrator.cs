using System.Security.Cryptography;
using System.Text;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Adapters.Projects;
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
    AssociationPolicyResolver? policyResolver = null) : IAssociationScoringOrchestrator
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
        try
        {
            return await ScoreCoreAsync(command, context, startTimestamp, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _metrics.RecordAssociationLatency(context.TenantBinding.TenantId, _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds);
        }
    }

    private async ValueTask<ScoreMailboxMessageAssociation> ScoreCoreAsync(
        ScoreMailboxMessageAssociation command,
        ChatBotGatewayContext context,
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

        TimeSpan remaining = ScoringBudget - _timeProvider.GetElapsedTime(startTimestamp);
        using var timeout = new CancellationTokenSource(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, _timeProvider);
        using var lookup = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        EffectiveAssociationPolicy? effective = null;
        if (policyResolver is not null && remaining > TimeSpan.Zero)
        {
            try
            {
                effective = await policyResolver.ResolveAsync(tenant, lookup.Token).AsTask().WaitAsync(lookup.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // A policy that cannot be observed within the scoring budget cannot authorize a disposition.
            }
        }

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
        bool missingProjectScope = matchedRules.Any(rule => !AssociationScoringInput.IsTenantProject(rule.TargetRef, tenant)) ||
            additionalRuleTargets.Length > 0 && !await AuthorizeRuleTargetsAsync(
                authorizer, authority, additionalRuleTargets, lookup.Token, cancellationToken).ConfigureAwait(false);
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
                directory = await FindCandidatesAsync(
                    new ProjectDirectoryAssociationRequest(tenant, source.ConversationId, source.ThreadId, claims,
                        context.Submission.CorrelationId, CheckConversationAmbiguity: true),
                    lookup.Token, cancellationToken).ConfigureAwait(false);
            }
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
        AssociationScoringComputation computation = DeterministicAssociationScorer.Score(new AssociationScoringInput(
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
            directory.ConversationAmbiguous));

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

    private static AssociationDeterministicSignal VerifiedSignal(
        MailboxAssociationContextView source, EffectiveAssociationPolicy policy, string project, AssociationSignalClass signalClass, string? rule = null)
    {
        string payload = $"{source.CaptureDigest}|{policy.Thresholds.PolicyVersion}|{signalClass}|{project}|{rule}";
        string fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
        return new(signalClass, project, $"association-source:{fingerprint}", fingerprint, M0VerifiedSignalWeight,
            policy.RequiredEvidence.Contains(signalClass));
    }

    private static async ValueTask<bool> AuthorizeRuleTargetsAsync(ChatBotRequestAuthorizer authorizer,
        ChatBotAuthorityPrincipal authority, string[] projects, CancellationToken lookupToken, CancellationToken cancellationToken)
    {
        try
        {
            lookupToken.ThrowIfCancellationRequested();
            return await authorizer.HasAssociationRuleProjectAuthoritiesAsync(authority, projects, lookupToken)
                .AsTask().WaitAsync(lookupToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async ValueTask<ProjectDirectoryAssociationResult> FindCandidatesAsync(
        ProjectDirectoryAssociationRequest request,
        CancellationToken lookupToken,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            lookupToken.ThrowIfCancellationRequested();
            ProjectDirectoryAssociationResult result = await projectDirectory.FindAuthorizedCandidatesAsync(request, lookupToken)
                .AsTask().WaitAsync(lookupToken).ConfigureAwait(false);
            lookupToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ProjectDirectoryAssociationResult.Unavailable();
        }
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
