namespace Hexalith.ChatBot.Server.Audit;

/// <summary>Durable non-mutating attempt evidence, stored outside owner events, status, audit chains and idempotency.</summary>
internal interface IChatBotAttemptSink
{
    /// <summary>Returns true only after durable acknowledgement of the redacted attempt.</summary>
    ValueTask<bool> RecordAsync(ChatBotAttemptRecord attempt, CancellationToken cancellationToken);
}
