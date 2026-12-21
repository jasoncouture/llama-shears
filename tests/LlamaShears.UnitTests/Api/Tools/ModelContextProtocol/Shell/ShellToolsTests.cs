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
