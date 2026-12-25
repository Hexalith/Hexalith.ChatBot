using Hexalith.ChatBot.Server.Gateway;

namespace Hexalith.ChatBot.Server.Gateway.Stages;

internal interface ICommandDispatcher
{
    /// <summary>Proves the current correction before reserving a new decision round.</summary>
    ValueTask<string?> ValidateFreshCorrectionAsync(ChatBotGatewayContext context, Association.AssociationDecisionInput input,
        CancellationToken cancellationToken) => ValueTask.FromResult<string?>(Contracts.Messages.ChatBotMessageCodes.DependencyDegraded);

    ValueTask<ChatBotDispatchResult> DispatchAsync(ChatBotGatewayContext context, CancellationToken cancellationToken);
}
