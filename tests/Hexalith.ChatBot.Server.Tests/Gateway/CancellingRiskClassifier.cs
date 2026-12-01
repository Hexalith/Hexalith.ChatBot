using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>A classifier that is cancelled either by its own dependency or by aborting the caller.</summary>
/// <param name="caller">The caller's token source to abort, or <see langword="null"/> for a dependency-owned cancellation.</param>
internal sealed class CancellingRiskClassifier(CancellationTokenSource? caller) : IRiskClassifier
{
    /// <summary>Gets the number of classifications attempted.</summary>
    public int Calls { get; private set; }

    /// <inheritdoc />
    public ValueTask<ChatBotRiskClassification> ClassifyAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        Calls++;
        if (caller is null)
        {
            throw new OperationCanceledException("synthetic classifier dependency timeout");
        }

        caller.Cancel();
        cancellationToken.ThrowIfCancellationRequested();
        throw new InvalidOperationException("The caller token was not linked to the classifier.");
    }
}
