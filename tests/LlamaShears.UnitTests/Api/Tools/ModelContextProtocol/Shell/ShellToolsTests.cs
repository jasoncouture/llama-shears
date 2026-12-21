using System.Diagnostics;
using LlamaShears.Api.Tools.ModelContextProtocol.Shell;
using LlamaShears.UnitTests.Api.Tools.ModelContextProtocol.Filesystem;
using Microsoft.Extensions.Logging.Abstractions;

namespace LlamaShears.UnitTests.Api.Tools.ModelContextProtocol.Shell;

public sealed class ShellToolsTests
{
    private static readonly TimeSpan _waitTimeout = TimeSpan.FromSeconds(30);

    // Regression: cancelling shell_run (the user interrupting the turn)
    // threw OperationCanceledException but left the command running;
    // only the 5-minute timeout killed the process tree.
    [Test]
    public async Task RegressionCancelledCallKillsTheCommand()
    {
        using var workspace = TempWorkspace.Create();
        var tool = CreateTool(workspace);
        using var pidWritten = PidFile.Watch(workspace.Root, "child.pid");
        using var call = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(_waitTimeout);

        var run = tool.RunAsync(
            "sleep 60 & echo $! > child.tmp && mv child.tmp child.pid; wait",
            cancellationToken: call.Token);
        var pid = await pidWritten.ReadAsync(timeout.Token);
        await call.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(async () => await run);
        await WaitForExitAsync(pid, timeout.Token);
    }

    // Regression: a background job (`cmd &`) keeps the output pipes open
    // after bash exits, and shell_run waited for EOF on them with no
    // timeout. "echo started; sleep 60 &" took 60 seconds; a server started
    // with & hung the call forever.
    [Test]
    public async Task RegressionBackgroundJobDoesNotHoldTheCall()
    {
        using var workspace = TempWorkspace.Create();
        var tool = CreateTool(workspace);
        using var timeout = new CancellationTokenSource(_waitTimeout);
        try
        {
            var result = await tool.RunAsync(
                "echo started; sleep 60 & echo $! > job.tmp && mv job.tmp job.pid",
                cancellationToken: CancellationToken.None).WaitAsync(timeout.Token);

            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.TimedOut).IsFalse();
            await Assert.That(result.Output).Contains("started");
        }
        finally
        {
            var pidPath = workspace.PathOf("job.pid");
            if (File.Exists(pidPath))
            {
                using var job = Process.GetProcessById(int.Parse(File.ReadAllText(pidPath).Trim(), System.Globalization.CultureInfo.InvariantCulture));
                job.Kill();
            }
        }
    }

    private static ShellTools CreateTool(TempWorkspace workspace) =>
        new(new StubAgentWorkspaceLocator(workspace.Workspace), NullLogger<ShellTools>.Instance);

    private static async Task WaitForExitAsync(int pid, CancellationToken cancellationToken)
    {
        Process child;
        try
        {
            child = Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            // Already exited and reaped.
            return;
        }

        using (child)
        {
            await child.WaitForExitAsync(cancellationToken);
        }
    }
}
