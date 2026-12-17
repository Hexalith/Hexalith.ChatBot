using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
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
    TimeProvider? timeProvider = null) : IAssociationScoringOrchestrator
{
    private const string Operation = nameof(ScoreMailboxMessageAssociation);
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

        (MailboxAssociationContextStatus? status, MailboxAssociationContextView? source) = mailboxContext is null
            ? default : await mailboxContext.ReadAsync(tenant, command.IntakeId, context.Submission.CorrelationId, cancellationToken).ConfigureAwait(false);
        if (source is null || source.MailboxId != command.SourceMailboxId || source.ConversationId != command.SourceConversationId ||
            source.ThreadId != command.SourceThreadId)
        {
            if (source is not null)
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

        AssociationThresholdPolicySnapshot policy = command.ThresholdPolicy ?? AssociationThresholdPolicySnapshot.DefaultM0;
        AssociationDeterministicSignal[] scoped = [.. (command.DeterministicSignals ?? [])
            .OfType<AssociationDeterministicSignal>()
            .Where(signal => AssociationScoringInput.IsTenantProject(signal.ProjectId, tenant) && authority.HasProject(signal.ProjectId))];
        AssociationDeterministicSignal[] claims = [.. scoped.Where(AssociationScoringInput.IsM0Signal)];
        bool malformed = command.DeterministicSignals is null || command.DeterministicSignals.Any(static signal => signal is null ||
                (AssociationScoringInput.IsM0Signal(signal) && string.IsNullOrWhiteSpace(signal.ProjectId))) ||
            scoped.Any(static signal => !Enum.IsDefined(signal.SignalClass)) ||
            claims.Any(static signal => !AssociationScoringInput.IsWellFormed(signal));

        ProjectDirectoryAssociationResult directory = malformed || !AssociationThresholdPolicyValidator.IsValid(policy) || claims.Length == 0
            ? new ProjectDirectoryAssociationResult(true, [], [])
            : await FindCandidatesWithinBudgetAsync(
                new ProjectDirectoryAssociationRequest(
                    tenant,
                    source.ConversationId,
                    source.ThreadId,
                    [.. AssociationScoringInput.OrderSignals(claims.Distinct())],
                    context.Submission.CorrelationId),
                startTimestamp,
                cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset detectedAt = clock.UtcNow;
        if (!authority.IsCurrent(detectedAt))
        {
            throw new ChatBotAuthorityLapsedException();
        }

        AssociationScoringComputation computation = DeterministicAssociationScorer.Score(new AssociationScoringInput(
            command.AssociationId,
            command.IntakeId,
            source.MailboxId,
            source.ConversationId,
            source.ThreadId,
            claims,
            directory.Candidates,
            directory.Exclusions,
            policy,
            detectedAt,
            context.Submission.CorrelationId,
            command.ExternalSender,
            command.StrictnessPolicy,
            command.Authenticity,
            directory.IsAvailable,
            malformed));

        cancellationToken.ThrowIfCancellationRequested();
        if (!authority.IsCurrent(clock.UtcNow))
        {
            throw new ChatBotAuthorityLapsedException();
        }

        return command with
        {
            ThresholdPolicy = AssociationThresholdPolicyValidator.IsValid(policy) ? policy : AssociationThresholdPolicySnapshot.DefaultM0,
            DeterministicSignals = computation.Signals,
            Candidates = computation.Candidates,
            Exclusions = computation.Exclusions,
            Result = computation.Result,
            ScoringKernelVersion = computation.Result.KernelVersion,
        };
    }

    private async ValueTask<ProjectDirectoryAssociationResult> FindCandidatesWithinBudgetAsync(
        ProjectDirectoryAssociationRequest request,
        long startTimestamp,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TimeSpan remaining = ScoringBudget - _timeProvider.GetElapsedTime(startTimestamp);
        if (remaining <= TimeSpan.Zero)
        {
            return ProjectDirectoryAssociationResult.Unavailable();
        }

        using var timeout = new CancellationTokenSource(remaining, _timeProvider);
        using var lookup = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        try
        {
            ProjectDirectoryAssociationResult result = await projectDirectory.FindAuthorizedCandidatesAsync(request, lookup.Token)
                .AsTask().WaitAsync(lookup.Token).ConfigureAwait(false);
            lookup.Token.ThrowIfCancellationRequested();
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
