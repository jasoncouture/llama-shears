namespace LlamaShears.UnitTests.Cron;

/// <summary>
/// Holds a fake sub-agent spawn open so a test can act on the cron store
/// while <c>FireSingleAsync</c> is between reading the job and writing it back.
/// </summary>
internal sealed class BlockingSpawn
{
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Started => _started.Task;

    public void Release() => _released.TrySetResult();

    public Task WaitAsync()
    {
        _started.TrySetResult();
        return _released.Task;
    }
}
