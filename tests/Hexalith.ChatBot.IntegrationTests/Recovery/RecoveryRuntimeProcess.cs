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

            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException("The recovery runtime probe exceeded its deadline.");
        }

        return await output.ConfigureAwait(false);
    }
}
