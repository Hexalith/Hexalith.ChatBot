using System.Diagnostics;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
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
    ChatBotRequestAuthorizer? authorizer = null) : IAssociationScoringOrchestrator
{
    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;

    public async ValueTask<ScoreMailboxMessageAssociation> ScoreAsync(
        ScoreMailboxMessageAssociation command,
        ChatBotGatewayContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(context);

        // Story 8.2: association-scoring latency (operation-class `association`), full orchestration duration.
        long startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            return await ScoreCoreAsync(command, context, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _metrics.RecordAssociationLatency(context.TenantBinding.TenantId, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds);
        }
    }

    private async ValueTask<ScoreMailboxMessageAssociation> ScoreCoreAsync(
        ScoreMailboxMessageAssociation command,
        ChatBotGatewayContext context,
        CancellationToken cancellationToken)
    {
        string tenant = context.TenantBinding.TenantId;
        if (context.Actor.Principal is not ChatBotAuthorityPrincipal authority || authority.Context.TenantId != tenant ||
            authorizer is null || !MailboxAssociationProjectionBinding.IsIntakeId(command.IntakeId) ||
            !await authorizer.HasOperationResourceAuthoritiesAsync(authority, [command.IntakeId], nameof(ScoreMailboxMessageAssociation),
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
        ProjectDirectoryAssociationResult directory = await projectDirectory
            .FindAuthorizedCandidatesAsync(
                new ProjectDirectoryAssociationRequest(
                    tenant,
                    source.ConversationId,
                    source.ThreadId,
                    command.DeterministicSignals,
                    context.Submission.CorrelationId),
                cancellationToken)
            .ConfigureAwait(false);

        if (!authority.IsCurrent(clock.UtcNow)) { throw new ChatBotAuthorityLapsedException(); }

        AssociationScoringComputation computation = directory.IsAvailable
            ? DeterministicAssociationScorer.Score(new AssociationScoringInput(
                command.AssociationId,
                command.IntakeId,
                command.SourceMailboxId,
                command.SourceConversationId,
                command.SourceThreadId,
                command.DeterministicSignals,
                directory.Candidates,
                directory.Exclusions,
                policy,
                string.IsNullOrWhiteSpace(command.ScoringKernelVersion)
                    ? DeterministicAssociationScorer.CurrentKernelVersion
                    : command.ScoringKernelVersion,
                clock.UtcNow,
                context.Submission.CorrelationId,
                command.ExternalSender,
                command.StrictnessPolicy,
                command.Authenticity))
            : FailClosed(command, context, policy, directory.Exclusions, clock.UtcNow);

        return command with
        {
            ThresholdPolicy = policy,
            Candidates = computation.Candidates,
            Exclusions = computation.Exclusions,
            Result = computation.Result,
            ScoringKernelVersion = computation.Result.KernelVersion,
        };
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

    private static AssociationScoringComputation FailClosed(
        ScoreMailboxMessageAssociation command,
        ChatBotGatewayContext context,
        AssociationThresholdPolicySnapshot policy,
        IReadOnlyList<AssociationExclusion> exclusions,
        DateTimeOffset detectedAt)
        => new(
            new AssociationScoringResult(
                0.0,
                AssociationThresholdBand.FailClosed,
                AssociationScoringOutcome.FailedClosed,
                [AssociationReasonCode.AuthorizationEvidenceUnavailable],
                string.IsNullOrWhiteSpace(command.ScoringKernelVersion)
                    ? DeterministicAssociationScorer.CurrentKernelVersion
                    : command.ScoringKernelVersion,
                detectedAt.ToUniversalTime(),
                command.SourceMailboxId,
                command.IntakeId,
                command.SourceConversationId,
                command.SourceThreadId,
                context.Submission.CorrelationId,
                DeterministicAssociationScorer.MetadataOnlyRedactionState,
                DeterministicAssociationScorer.CollaborationRetentionClass,
                DeterministicAssociationScorer.ResultSchemaVersion,
                command.ExternalSender,
                command.StrictnessPolicy,
                "authorization-evidence-unavailable"),
            [],
            exclusions);
}
