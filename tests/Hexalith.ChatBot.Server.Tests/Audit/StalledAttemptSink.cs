using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Tests.Audit;

/// <summary>A sink that holds acknowledgement independently of its cancellation token.</summary>
internal sealed class StalledAttemptSink : IChatBotAttemptSink
{
    internal TaskCompletionSource<CancellationToken> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <inheritdoc />
    public ValueTask<bool> RecordAsync(ChatBotAttemptRecord attempt, CancellationToken cancellationToken)
    {
        Started.TrySetResult(cancellationToken);
        return new(Completion.Task);
    }
}
