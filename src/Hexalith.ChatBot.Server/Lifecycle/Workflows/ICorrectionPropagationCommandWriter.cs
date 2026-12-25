using Hexalith.ChatBot.Server.Operations;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal interface ICorrectionPropagationCommandWriter
{
    /// <summary>Maximum stream reads to wait for an asynchronous command commit to become visible.</summary>
    int CommitPollAttempts => 1;

    /// <summary>Delay between asynchronous commit-visibility polls.</summary>
    TimeSpan CommitPollDelay => TimeSpan.Zero;

    /// <summary>Reads the current correction from the authoritative association stream.</summary>
    ValueTask<GovernedOperationState?> ReadAsync(CorrectionPropagationRequest request, CancellationToken cancellationToken)
        => ValueTask.FromResult<GovernedOperationState?>(null);

    ValueTask SubmitAsync<TCommand>(
        CorrectionPropagationRequest request,
        string commandType,
        TCommand command,
        CancellationToken cancellationToken);
}
