using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Stages;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Observes attempted idempotency mutations without altering the underlying in-memory store's behavior.</summary>
/// <param name="clock">The fixture clock used by the underlying store.</param>
internal sealed class SyntheticPolicyReservationRecorder(ISystemClock clock) : IIdempotencyStore
{
    private readonly InMemoryCoarseIdempotencyStore _inner = new(clock);
    private int _mutationCalls;

    /// <summary>Gets the number of attempted mutations, including preparation, confirmation, and aborts.</summary>
    internal int MutationCalls => Volatile.Read(ref _mutationCalls);

    /// <summary>Gets the number of current reservation records.</summary>
    internal int RecordCount => _inner.RecordCount;

    /// <inheritdoc />
    public ValueTask<CoarseIdempotencyDecision> RecordAdmissionAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _mutationCalls);
        return _inner.RecordAdmissionAsync(context, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> PrepareDispatchAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse outcome, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _mutationCalls);
        return _inner.PrepareDispatchAsync(metadata, outcome, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> BindDispatchTargetAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse outcome,
        string aggregateId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _mutationCalls);
        return _inner.BindDispatchTargetAsync(metadata, outcome, aggregateId, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> ConfirmSdkSubmissionAcceptedAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse outcome,
        string aggregateId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _mutationCalls);
        return _inner.ConfirmSdkSubmissionAcceptedAsync(metadata, outcome, aggregateId, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask RecordOutcomeAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse outcome, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _mutationCalls);
        return _inner.RecordOutcomeAsync(metadata, outcome, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask AbortAdmissionAsync(CoarseIdempotencyMetadata metadata, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _mutationCalls);
        return _inner.AbortAdmissionAsync(metadata, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask AbortUndispatchedAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse outcome, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _mutationCalls);
        return _inner.AbortUndispatchedAsync(metadata, outcome, cancellationToken);
    }
}
