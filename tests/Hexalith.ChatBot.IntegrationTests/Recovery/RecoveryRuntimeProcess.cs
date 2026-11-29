using System.Diagnostics;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

/// <summary>Bounds subprocess output and exit waits for live recovery runtime probes.</summary>
internal static class RecoveryRuntimeProcess
{
    /// <summary>Drains both streams and waits for process exit under a single deadline.</summary>
    /// <param name="process">The started subprocess with redirected output and error streams.</param>
    /// <param name="timeout">The deadline shared by stream drainage and process exit.</param>
    /// <param name="cancellationToken">The caller's cancellation token.</param>
    /// <returns>The standard output of the exited subprocess.</returns>
    internal static async Task<string> ReadOutputAsync(
        Process process,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(process);
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        // Start both reads before waiting. A child can block writing one pipe while the other stays open.
        Task<string> output = process.StandardOutput.ReadToEndAsync(deadline.Token);
        Task<string> error = process.StandardError.ReadToEndAsync(deadline.Token);
        Task exit = process.WaitForExitAsync(deadline.Token);
        try
        {
            await Task.WhenAll(output, error, exit).WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            bool canceledByCaller = cancellationToken.IsCancellationRequested;
            Exception? cleanupFailure = await TerminateAndReapAsync(process).ConfigureAwait(false);
            if (canceledByCaller)
            {
                throw new OperationCanceledException("The recovery runtime probe was canceled.", cleanupFailure, cancellationToken);
            }

            throw new TimeoutException("The recovery runtime probe exceeded its deadline.", cleanupFailure);
        }

        return await output.ConfigureAwait(false);
    }

    private static async Task<Exception?> TerminateAndReapAsync(Process process)
    {
        Exception? terminationFailure = null;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
            // The process exited between the check and the termination request.
        }
        catch (Exception exception)
        {
            terminationFailure = exception;
        }

        // After the direct child exits, the OS may have reparented descendants that still hold its pipes.
        // The probe deadline bounds drainage even in that case. Only the direct child can be reaped here.
        using CancellationTokenSource reapDeadline = new(TimeSpan.FromSeconds(5));
        try
        {
            await process.WaitForExitAsync(reapDeadline.Token).ConfigureAwait(false);
            return terminationFailure;
        }
        catch (Exception exception)
        {
            return terminationFailure is null ? exception : new AggregateException(terminationFailure, exception);
        }
    }
}
