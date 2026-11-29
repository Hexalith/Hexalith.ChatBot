using System.Diagnostics;

using Shouldly;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

/// <summary>Checks process output, deadlines and cleanup for the runtime probes.</summary>
public sealed class RecoveryRuntimeProcessTests
{
    /// <summary>Checks that a blocked child has exited before timeout or cancellation returns.</summary>
    /// <param name="cancelCaller">Whether the caller cancels before the deadline.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaitThatEndsWithOpenPipesShouldReapTheChildAsync(bool cancelCaller)
    {
        CancellationToken testToken = TestContext.Current.CancellationToken;
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        using Process process = StartShell("printf 'ready\\n'; read -r unused");
        try
        {
            string? ready = await process.StandardOutput.ReadLineAsync(testToken).AsTask()
                .WaitAsync(TimeSpan.FromSeconds(10), testToken).ConfigureAwait(true);
            ready.ShouldBe("ready");

            TimeSpan deadline = cancelCaller ? TimeSpan.FromSeconds(30) : TimeSpan.FromMilliseconds(250);
            Task<string> probe = RecoveryRuntimeProcess.ReadOutputAsync(process, deadline, caller.Token);
            Task<string> watchdog = probe.WaitAsync(TimeSpan.FromSeconds(10), testToken);
            if (cancelCaller)
            {
                caller.Cancel();
                OperationCanceledException cancellation = await Should.ThrowAsync<OperationCanceledException>(() => watchdog)
                    .ConfigureAwait(true);
                cancellation.CancellationToken.ShouldBe(caller.Token);
            }
            else
            {
                TimeoutException timeout = await Should.ThrowAsync<TimeoutException>(() => watchdog).ConfigureAwait(true);
                timeout.Message.ShouldBe("The recovery runtime probe exceeded its deadline.");
            }

            process.HasExited.ShouldBeTrue();
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(true);
            }
        }
    }

    /// <summary>Checks that inherited pipes cannot block the deadline after the direct child exits.</summary>
    [Fact]
    public async Task ExitedProbeWithInheritedPipesShouldStillTimeOutAsync()
    {
        CancellationToken testToken = TestContext.Current.CancellationToken;
        string released = Path.GetTempFileName();
        try
        {
            using Process process = StartShell(
                "exec 3<&0; (printf 'ready\\n'; read -r unused <&3; exec 1>&- 2>&-; printf done > \"$1\") & exit 0",
                released);
            try
            {
                await process.WaitForExitAsync(testToken).WaitAsync(TimeSpan.FromSeconds(10), testToken).ConfigureAwait(true);
                process.ExitCode.ShouldBe(0);
                string? ready = await process.StandardOutput.ReadLineAsync(testToken).AsTask()
                    .WaitAsync(TimeSpan.FromSeconds(10), testToken).ConfigureAwait(true);
                ready.ShouldBe("ready");

                TimeoutException timeout = await Should.ThrowAsync<TimeoutException>(() =>
                    RecoveryRuntimeProcess.ReadOutputAsync(process, TimeSpan.FromMilliseconds(250), testToken)
                        .WaitAsync(TimeSpan.FromSeconds(10), testToken)).ConfigureAwait(true);

                timeout.Message.ShouldBe("The recovery runtime probe exceeded its deadline.");
                new FileInfo(released).Length.ShouldBe(0);
            }
            finally
            {
                // The direct child has exited. Release the background descendant with the fixture-owned stdin.
                process.StandardInput.Close();
                using CancellationTokenSource cleanupDeadline = new(TimeSpan.FromSeconds(5));
                while (new FileInfo(released).Length == 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(25), cleanupDeadline.Token).ConfigureAwait(true);
                }
            }
        }
        finally
        {
            File.Delete(released);
        }
    }

    /// <summary>Checks that ordinary output and a nonzero exit code remain available.</summary>
    [Fact]
    public async Task CompletedProbeShouldExposeOutputAndExitCodeAsync()
    {
        using Process process = StartShell("printf 'runtime\\n'; printf 'diagnostic\\n' >&2; exit 7");
        string output = await RecoveryRuntimeProcess.ReadOutputAsync(
            process,
            TimeSpan.FromSeconds(10),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        output.ShouldBe("runtime\n");
        process.ExitCode.ShouldBe(7);
    }

    private static Process StartShell(string command, params string[] arguments)
    {
        const string Shell = "/bin/sh";
        Assert.SkipUnless(File.Exists(Shell), "The child-process fixture uses a POSIX shell.");
        ProcessStartInfo start = new(Shell)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(command);
        start.ArgumentList.Add("recovery-probe");
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return Process.Start(start).ShouldNotBeNull();
    }
}
