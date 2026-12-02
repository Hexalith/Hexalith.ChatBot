using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Stages;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Delegates to a real idempotency store, but can make the reservation, preparation, target binding, release or receipt write fail as scripted.</summary>
/// <param name="inner">The store that keeps the real reservation state.</param>
internal sealed class FaultingIdempotencyStore(IIdempotencyStore inner) : IIdempotencyStore
{
    /// <summary>Gets the failure raised by every reservation, when scripted.</summary>
    public Func<Exception>? RecordAdmissionFailure { get; init; }

    /// <summary>Gets the failure raised by every dispatch preparation, when scripted.</summary>
    public Func<Exception>? PrepareDispatchFailure { get; init; }

    /// <summary>Gets the failure raised by every dispatch target binding, when scripted.</summary>
    public Func<Exception>? BindDispatchTargetFailure { get; init; }

    /// <summary>Gets the failure raised by every admission release, when scripted.</summary>
    public Func<Exception>? AbortAdmissionFailure { get; init; }

    /// <summary>Gets the failure raised by every receipt write, when scripted.</summary>
    public Func<Exception>? RecordOutcomeFailure { get; init; }

    /// <summary>Gets the number of admission releases attempted.</summary>
    public int AbortAdmissionCalls { get; private set; }

    /// <summary>Gets the number of receipt writes attempted.</summary>
    public int RecordOutcomeCalls { get; private set; }

    /// <summary>Gets the number of releases of a prepared, undispatched reservation attempted.</summary>
    public int AbortUndispatchedCalls { get; private set; }

    /// <inheritdoc />
    public ValueTask<CoarseIdempotencyDecision> RecordAdmissionAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        => RecordAdmissionFailure is { } failure ? ValueTask.FromException<CoarseIdempotencyDecision>(failure()) : inner.RecordAdmissionAsync(context, cancellationToken);

    /// <inheritdoc />
    public ValueTask<bool> PrepareDispatchAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse outcome, CancellationToken cancellationToken)
        => PrepareDispatchFailure is { } failure ? ValueTask.FromException<bool>(failure()) : inner.PrepareDispatchAsync(metadata, outcome, cancellationToken);

    /// <inheritdoc />
    public ValueTask<bool> BindDispatchTargetAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse preparedOutcome,
        string aggregateId, CancellationToken cancellationToken)
        => BindDispatchTargetFailure is { } failure ? ValueTask.FromException<bool>(failure()) : inner.BindDispatchTargetAsync(metadata, preparedOutcome, aggregateId, cancellationToken);

    /// <inheritdoc />
    public ValueTask<bool> ConfirmSdkSubmissionAcceptedAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse preparedOutcome,
        string aggregateId, CancellationToken cancellationToken)
        => inner.ConfirmSdkSubmissionAcceptedAsync(metadata, preparedOutcome, aggregateId, cancellationToken);

    /// <inheritdoc />
    public ValueTask RecordOutcomeAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse outcome, CancellationToken cancellationToken)
    {
        RecordOutcomeCalls++;
        return RecordOutcomeFailure is { } failure ? ValueTask.FromException(failure()) : inner.RecordOutcomeAsync(metadata, outcome, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask AbortAdmissionAsync(CoarseIdempotencyMetadata metadata, CancellationToken cancellationToken)
    {
        AbortAdmissionCalls++;
        return AbortAdmissionFailure is { } failure ? ValueTask.FromException(failure()) : inner.AbortAdmissionAsync(metadata, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask AbortUndispatchedAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse preparedOutcome,
        CancellationToken cancellationToken)
    {
        AbortUndispatchedCalls++;
        return inner.AbortUndispatchedAsync(metadata, preparedOutcome, cancellationToken);
    }
}
