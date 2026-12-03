using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Tests.Audit;

internal sealed class RecordingAttemptSink(bool available = true, Action<ChatBotAttemptRecord>? onRecord = null) : IChatBotAttemptSink
{
    internal List<ChatBotAttemptRecord> Records { get; } = [];

    public ValueTask<bool> RecordAsync(ChatBotAttemptRecord attempt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!available)
        {
            throw new IOException("protected-attempt-backend-sentinel");
        }

        lock (Records)
        {
            Records.Add(attempt);
        }
        onRecord?.Invoke(attempt);
        return ValueTask.FromResult(true);
    }
}
