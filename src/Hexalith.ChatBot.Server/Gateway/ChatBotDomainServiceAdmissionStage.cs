using System.Text.Json;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.DomainService;

namespace Hexalith.ChatBot.Server.Gateway;

internal sealed class ChatBotDomainServiceAdmissionStage(
    ChatBotCommandAdmissionPipeline admission,
    IIdempotencyStore idempotencyStore,
    IChatBotAdmissionMarker admissionMarker,
    ChatBotRequestContextResolver requestContextResolver,
    ChatBotRequestAuthorizer? requestAuthorizer = null) : IDomainServiceAdmissionStage
{
    public string Name => "chatbot-command-gateway";

    public async Task<DomainServiceAdmissionResult> EvaluateAsync(
        DomainServiceAdmissionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        // A signed admission marker proves transport integrity, never accepted A6 protection or isolation.
        if (TenantPolicyPersistenceGate.Denies(context.Command.CommandType))
        {
            ChatBotRequestContext? issuer = requestContextResolver.ResolveCommand(context.Command);
            if (issuer is null && admissionMarker.IsValid(context.Command))
            {
                issuer = requestContextResolver.ResolveBoundGrantIssuer(context.Command);
            }

            string reason = issuer is null || issuer.SubjectId != context.Command.UserId
                ? ChatBotAuthorizationReasonCodes.AuthenticationDenied
                : issuer.TenantId != context.Command.TenantId
                    ? ChatBotAuthorizationReasonCodes.TenantMismatch
                    : ChatBotRefusalReasonCodes.PolicySnapshotUnavailable;
            return await RejectTransportAsync(context.Command, issuer, reason, cancellationToken).ConfigureAwait(false);
        }

        if (context.Command.CommandType == nameof(Operations.RecordWorkflowReviewTransition))
        {
            return admissionMarker.IsValid(context.Command) && requestContextResolver.IsReviewWorkflow(context.Command)
                ? Rejected(context.Command, ChatBotCommandAdmissionPipeline.RefuseUnavailableOwnerTransaction(cancellationToken))
                : await RejectTransportAsync(context.Command, requestContextResolver.ResolveCommand(context.Command),
                    ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
        }

        if (admissionMarker.IsValid(context.Command))
        {
            // Recognize the signed system workload solely to refuse its terminal write. It must not
            // obtain a principal usable by the marked admission path below.
            if (ChatBotCommandAdmissionCatalog.IsExecutorTerminalCommand(context.Command.CommandType) &&
                requestContextResolver.IsAiExecutionCoordinator(context.Command))
            {
                return Rejected(context.Command, ChatBotCommandAdmissionPipeline.RefuseMarkedExecutorTerminal(context.Command, cancellationToken));
            }

            if (context.Command.CommandType is nameof(GrantChatBotAuthority) or nameof(RevokeChatBotAuthority))
            {
                ChatBotRequestContext? issuer = requestContextResolver.ResolveBoundGrantIssuer(context.Command);
                if (requestAuthorizer is null || issuer is null ||
                    context.Command.UserId != issuer.SubjectId || context.Command.TenantId != issuer.TenantId ||
                    !TryReadPayload(context.Command.Payload, out JsonElement change) ||
                    !ChatBotCanonicalDispatchTarget.TryResolve(context.Command.CommandType, change, out string? target) ||
                    target != context.Command.AggregateId)
                {
                    return await RejectTransportAsync(context.Command, issuer, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
                }

                ChatBotAuthorityDecision current = await requestAuthorizer.AuthorizeAsync(issuer, context.Command.CommandType,
                    false, change, cancellationToken).ConfigureAwait(false);
                if (!current.IsAllowed || !requestAuthorizer.IsCurrent(current.Principal!))
                {
                    return await RejectTransportAsync(context.Command, issuer, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
                }
            }

            ChatBotRequestContext? signedIssuer = requestContextResolver.ResolveCommand(context.Command)
                ?? requestContextResolver.ResolveBoundGrantIssuer(context.Command);
            string? commitReason = signedIssuer is null || signedIssuer.SubjectId != context.Command.UserId
                ? ChatBotAuthorizationReasonCodes.AuthenticationDenied
                : signedIssuer.TenantId != context.Command.TenantId
                    ? ChatBotAuthorizationReasonCodes.TenantMismatch
                    : await admission.RevalidateMarkedCommitAsync(context.Command, signedIssuer, cancellationToken).ConfigureAwait(false);
            return commitReason is null ? DomainServiceAdmissionResult.Accepted()
                : await RejectTransportAsync(context.Command, signedIssuer, commitReason, cancellationToken).ConfigureAwait(false);
        }

        ChatBotRequestContext? requestContext = requestContextResolver.ResolveCommand(context.Command);
        if (requestContext is null || !string.Equals(context.Command.UserId, requestContext.SubjectId, StringComparison.Ordinal))
        {
            return await RejectTransportAsync(context.Command, requestContext, ChatBotAuthorizationReasonCodes.AuthenticationDenied, cancellationToken).ConfigureAwait(false);
        }

        if (!string.Equals(context.Command.TenantId, requestContext.TenantId, StringComparison.Ordinal))
        {
            return await RejectTransportAsync(context.Command, requestContext, ChatBotAuthorizationReasonCodes.TenantMismatch, cancellationToken).ConfigureAwait(false);
        }

        // Only the protected gateway path can bind source, policy and participating audit facts.
        if (Association.AssociationDecisionInput.Supports(context.Command.CommandType) ||
            context.Command.CommandType == nameof(Contracts.Commands.ReprocessEmailAssociation))
        {
            return await RejectTransportAsync(context.Command, requestContext, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
        }

        if (!TryCreateSubmission(context.Command, requestContext, out ChatBotCommandSubmission? submission, out string reasonCode))
        {
            return Rejected(context.Command, reasonCode);
        }

        if (!ChatBotCanonicalDispatchTarget.TryResolve(context.Command.CommandType, (JsonElement)submission!.Request.Command!, out string? canonicalTarget) ||
            !string.Equals(context.Command.AggregateId, canonicalTarget, StringComparison.Ordinal))
        {
            return await RejectTransportAsync(context.Command, requestContext, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
        }

        ChatBotCommandAdmissionDecision decision = await admission
            .AdmitSdkAsync(submission!, cancellationToken)
            .ConfigureAwait(false);

        if (decision.IsAccepted)
        {
            if (decision.Idempotency is not null)
            {
                await idempotencyStore
                    .AbortAdmissionAsync(decision.Idempotency, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (decision.Context!.Actor.Principal is Hexalith.ChatBot.Server.Authorization.ChatBotAuthorityPrincipal principal &&
                !admission.IsCurrent(principal))
            {
                return await RejectTransportAsync(context.Command, requestContext, ChatBotAuthorizationReasonCodes.AuthorizationDenied, cancellationToken).ConfigureAwait(false);
            }

            return DomainServiceAdmissionResult.Accepted();
        }

        // A replay must not re-enter the owner handler. The legacy SDK admission result has no read-only
        // success response shape, so this path preserves its typed no-op refusal.
        if (decision.Kind == ChatBotCommandAdmissionDecisionKind.ReplayPriorOutcome)
        {
            return Rejected(context.Command, ChatBotAuthorizationReasonCodes.DuplicateReplayPriorOutcome);
        }

        return Rejected(context.Command, decision.ReasonCode ?? ChatBotAuthorizationReasonCodes.AuthorizationDenied);
    }

    /// <summary>Preserves transport denial ordering for the intentionally unsupported command without admitting work.</summary>
    public async Task<DomainServiceTerminalRefusal> RefuseUnsupportedAsync(
        DomainServiceTerminalRefusalContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Keep the detached SDK snapshot ordinal and lossless: spelling, ambiguity, null and empty are evidence.
        CommandEnvelope command = new(context.MessageId, context.TenantId, context.Domain, context.AggregateId,
            context.CommandType, context.Payload.ToArray(), context.CorrelationId, context.CausationId, context.UserId,
            context.Extensions?.ToDictionary(static pair => pair.Key, static pair => pair.Value!, StringComparer.Ordinal));
        ChatBotRequestContext? issuer = requestContextResolver.ResolveCommand(command);
        string reason = issuer is null || !string.Equals(command.UserId, issuer.SubjectId, StringComparison.Ordinal)
            ? ChatBotAuthorizationReasonCodes.AuthenticationDenied
            : !string.Equals(command.TenantId, issuer.TenantId, StringComparison.Ordinal)
                ? ChatBotAuthorizationReasonCodes.TenantMismatch
                : !TryReadPayload(command.Payload, out _)
                    ? ChatBotAuthorizationReasonCodes.InvalidCommandPayload
                    : ChatBotAuthorizationReasonCodes.AuthorizationDenied;
        // ExecuteAdminQueueOperation has no canonical dispatch target. It can only produce a rejection.
        if (reason != ChatBotAuthorizationReasonCodes.InvalidCommandPayload)
        {
            await admission.RejectTransportAsync(command, issuer, reason, cancellationToken).ConfigureAwait(false);
        }
        return DomainServiceTerminalRefusal.Reject(CreateRejection(command, reason));
    }

    private async Task<DomainServiceAdmissionResult> RejectTransportAsync(CommandEnvelope command, ChatBotRequestContext? context, string reasonCode, CancellationToken cancellationToken)
    {
        if (reasonCode != ChatBotMessageCodes.CanonicalExecutionUnavailable)
        {
            await admission.RejectTransportAsync(command, context, reasonCode, cancellationToken).ConfigureAwait(false);
        }

        return Rejected(command, reasonCode);
    }

    private static bool TryCreateSubmission(
        CommandEnvelope command,
        ChatBotRequestContext requestContext,
        out ChatBotCommandSubmission? submission,
        out string reasonCode)
    {
        submission = null;
        reasonCode = string.Empty;

        if (!TryReadPayload(command.Payload, out JsonElement payload))
        {
            reasonCode = ChatBotAuthorizationReasonCodes.InvalidCommandPayload;
            return false;
        }

        string? taskId = SafeExtension(command, "taskId");
        string? replayRunId = SafeExtension(command, "replayRunId");
        submission = new ChatBotCommandSubmission(
            requestContext.Principal,
            new CommandSubmissionRequest
            {
                CommandId = command.MessageId,
                CommandType = command.CommandType,
                Command = payload,
                RequestSchemaVersion = CommandSubmissionRequestRequestSchemaVersion.V1,
            },
            command.CorrelationId,
            ChatBotTaskId.TryParse(taskId, out ChatBotTaskId parsedTaskId) ? parsedTaskId.Value : null,
            requestContext.Origin,
            replayRunId);
        return true;
    }

    private static bool TryReadPayload(byte[] payload, out JsonElement element)
    {
        element = default;
        try
        {
            using JsonDocument document = JsonDocument.Parse(payload);
            element = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? SafeExtension(CommandEnvelope command, string key)
    {
        if (command.Extensions is null ||
            !command.Extensions.TryGetValue(key, out string? value))
        {
            return null;
        }

        return AuditMetadata.SafeOptionalToken(value);
    }

    // This stops the ChatBot handler, but the SDK can persist the rejection result in the owner stream.
    // It does not establish zero-write owner refusal or satisfy A13.
    private static DomainServiceAdmissionResult Rejected(CommandEnvelope command, string reasonCode)
        => DomainServiceAdmissionResult.Rejected([CreateRejection(command, reasonCode)]);

    private static ChatBotDomainServiceAdmissionRejected CreateRejection(CommandEnvelope command, string reasonCode)
        => new(
            AuditMetadata.SafeOptionalToken(command.MessageId),
            AuditMetadata.SafeCommandName(command.CommandType),
            AuditMetadata.SafeOptionalToken(reasonCode) ?? ChatBotAuthorizationReasonCodes.AuthorizationDenied,
            AuditMetadata.SafeOptionalToken(command.CorrelationId));
}
