using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Gateway;

namespace Hexalith.ChatBot.Server.Lifecycle.StateModel;

internal sealed class CommandSubmissionLifecycleTransitionGuard : ILifecycleTransitionGuard
{
    public LifecycleTransitionValidation ValidateCommandSubmission(ChatBotGatewayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string? commandType = context.Submission.Request.CommandType;
        if (commandType == nameof(MarkEmailAssociationNeedsReview))
        {
            LifecycleTransitionDefinition mark = new(LifecycleStates.Received, LifecycleStates.NeedsReview);
            return AssociationDecisionInput.Permitted(commandType, context.Actor.RequestContext?.ActorClass ?? context.Actor.ActorType, ChatBotSurfaceOrigins.ToWireValue(context.Submission.Origin))
                ? LifecycleTransitionValidator.Validate(mark)
                : LifecycleTransitionValidation.Invalid(mark);
        }

        if (commandType == nameof(SkipEmailAssociation))
        {
            JsonElement payload = JsonSerializer.SerializeToElement(context.Submission.Request.Command);
            string? reason = AssociationDecisionInput.Permitted(commandType, context.Actor.RequestContext?.ActorClass ?? context.Actor.ActorType,
                ChatBotSurfaceOrigins.ToWireValue(context.Submission.Origin)) && payload.ValueKind == JsonValueKind.Object &&
                payload.EnumerateObject().Where(property => property.Name.Equals("reason", StringComparison.OrdinalIgnoreCase))
                    .Select(property => property.Value).ToArray() is [{ ValueKind: JsonValueKind.String } value] ? value.GetString() : null;
            return reason switch
            {
                "duplicate" => ResolveSkipTransition(LifecycleSkipTrigger.DuplicateSuppression),
                "declared-exclusion" => ResolveSkipTransition(LifecycleSkipTrigger.OutOfScopeMailbox),
                _ => LifecycleTransitionValidation.Invalid(new(LifecycleStates.Received, LifecycleStates.Skipped)),
            };
        }

        if (commandType == nameof(MarkEmailAssociationFailed))
        {
            LifecycleTransitionDefinition fail = new(LifecycleStates.Received, LifecycleStates.Failed);
            return AssociationDecisionInput.Permitted(commandType, context.Actor.RequestContext?.ActorClass ?? context.Actor.ActorType, ChatBotSurfaceOrigins.ToWireValue(context.Submission.Origin))
                ? LifecycleTransitionValidator.Validate(fail)
                : LifecycleTransitionValidation.Invalid(fail);
        }

        if (commandType == nameof(ReprocessEmailAssociation))
        {
            string actorClass = context.Actor.RequestContext?.ActorClass ?? context.Actor.ActorType;
            string origin = ChatBotSurfaceOrigins.ToWireValue(context.Submission.Origin);
            string priorState = context.AdmissionEvidence?.StageReferences.GetValueOrDefault("association-state")
                ?? LifecycleStates.Rejected;
            LifecycleTransitionDefinition reprocessEdge = new(priorState, LifecycleStates.Received);
            if (actorClass != "human" || origin != "ui" || !LifecycleTerminalStates.IsTerminal(priorState))
            {
                return LifecycleTransitionValidation.Invalid(reprocessEdge);
            }

            return LifecycleTransitionValidation.Valid(reprocessEdge);
        }

        if (commandType == nameof(RetryMailboxIntake))
        {
            return LifecycleTransitionValidation.Valid(new(LifecycleStates.Failed, LifecycleStates.Received));
        }

        if (commandType == nameof(AddWorkflowResolutionAnnotation))
        {
            // Appending rationale has no association lifecycle effect, including on terminal or corrected decisions.
            string? prior = context.AdmissionEvidence?.StageReferences.GetValueOrDefault("association-state");
            string state = prior switch
            {
                LifecycleStates.Associated or LifecycleStates.Rejected or LifecycleStates.Deferred or
                LifecycleStates.NeedsReview or LifecycleStates.Skipped or LifecycleStates.Failed or
                LifecycleStates.Corrected or LifecycleStates.Correcting or LifecycleStates.CorrectionDelayed => prior,
                nameof(LifecycleState.CorrectionDelayed) => nameof(LifecycleState.CorrectionDelayed),
                _ => "unchanged",
            };
            return LifecycleTransitionValidation.Valid(new(state, state));
        }

        LifecycleTransitionDefinition transition = commandType switch
        {
            nameof(AssociateEmailToProject) => new(LifecycleStates.NeedsReview, LifecycleStates.Associated),
            nameof(RejectEmailProjectAssociation) => new(LifecycleStates.NeedsReview, LifecycleStates.Rejected),
            nameof(DeferEmailProjectAssociation) => new(LifecycleStates.NeedsReview, LifecycleStates.Deferred),
            nameof(ResumeEmailAssociationReview) => new(LifecycleStates.Deferred, LifecycleStates.NeedsReview),
            nameof(CorrectEmailProjectAssociation) => new(
                context.AdmissionEvidence?.StageReferences.GetValueOrDefault("association-state") ?? LifecycleStates.Associated,
                LifecycleStates.Correcting),
            nameof(ApproveMailboxSourceDisable) => new(LifecycleStates.Active, LifecycleStates.Disabled),
            nameof(ApproveServiceClientDisable) => new(LifecycleStates.Active, LifecycleStates.Disabled),
            nameof(ApproveAiActorDisable) => new(LifecycleStates.Active, LifecycleStates.Disabled),
            nameof(ApproveCommandCapabilityDisable) => new(LifecycleStates.Active, LifecycleStates.Disabled),
            nameof(ApproveOutboundChannelDisable) => new(LifecycleStates.Active, LifecycleStates.Disabled),
            nameof(ApproveOutboundChannelQuarantine) => new(LifecycleStates.Active, LifecycleStates.Quarantined),
            nameof(ApproveCommandCapabilityQuarantine) => new(LifecycleStates.Active, LifecycleStates.Quarantined),
            nameof(ApproveAiActorQuarantine) => new(LifecycleStates.Active, LifecycleStates.Quarantined),
            nameof(ApproveMailboxSourceQuarantine) => new(LifecycleStates.Active, LifecycleStates.Quarantined),
            nameof(ApproveServiceClientQuarantine) => new(LifecycleStates.Active, LifecycleStates.Quarantined),
            _ => new LifecycleTransitionDefinition(LifecycleStates.Received, LifecycleStates.Proposed),
        };

        return LifecycleTransitionValidator.Validate(transition);
    }

    public LifecycleTransitionValidation ResolveSkipTransition(LifecycleSkipTrigger trigger)
    {
        // Both M1 skip triggers (duplicate-suppression, out-of-scope mailbox) are dispositions of a received
        // mailbox item, so both map to the same canonical terminal edge. The switch makes the mapping explicit
        // and exhaustive — an unmapped trigger fails closed as an invalid transition rather than defaulting.
        LifecycleTransitionDefinition transition = trigger switch
        {
            LifecycleSkipTrigger.DuplicateSuppression => new(LifecycleStates.Received, LifecycleStates.Skipped),
            LifecycleSkipTrigger.OutOfScopeMailbox => new(LifecycleStates.Received, LifecycleStates.Skipped),
            _ => new LifecycleTransitionDefinition(LifecycleStates.Received, trigger.ToString()),
        };

        return LifecycleTransitionValidator.Validate(transition);
    }
}
