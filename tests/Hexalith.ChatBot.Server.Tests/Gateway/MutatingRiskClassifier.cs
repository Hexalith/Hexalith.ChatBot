using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Rewrites another classifier's output, so tests can combine otherwise valid classification flags.</summary>
/// <param name="inner">The classifier producing the original output.</param>
/// <param name="mutate">The rewrite applied to the original output.</param>
internal sealed class MutatingRiskClassifier(IRiskClassifier inner, Func<ChatBotRiskClassification, ChatBotRiskClassification> mutate) : IRiskClassifier
{
    /// <inheritdoc />
    public async ValueTask<ChatBotRiskClassification> ClassifyAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        => mutate(await inner.ClassifyAsync(context, cancellationToken).ConfigureAwait(false));
}
