using Hexalith.ChatBot.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Gateway.Stages;

internal interface IParticipantResolutionOrchestrator
{
    ValueTask<ResolveMailboxMessageParticipants> ResolveAsync(
        ResolveMailboxMessageParticipants command,
        ChatBotGatewayContext context,
        CancellationToken cancellationToken);
    /// <summary>Provides fresh owner evidence only after exact intake authorization.</summary>
    ValueTask<ResumeParticipantResolutionReview> ResumeAsync(
        ResumeParticipantResolutionReview command, ChatBotGatewayContext context, CancellationToken cancellationToken)
        => throw new CommandDispatchValidationException("Participant review is unavailable.");
}
