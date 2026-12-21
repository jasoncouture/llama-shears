namespace LlamaShears.UnitTests.Api.Tools.ModelContextProtocol.Shell;

// Signals when a command moves its pid file into place. The command writes
// a temp file and renames it, so the rename means the pid is complete.
internal sealed class PidFile : IDisposable
{
    private readonly string _path;
    private readonly FileSystemWatcher _watcher;
    private readonly TaskCompletionSource _written = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private PidFile(string directory, string name)
    {
        _path = Path.Combine(directory, name);
        _watcher = new FileSystemWatcher(directory);
        _watcher.Renamed += OnChanged;
        _watcher.Created += OnChanged;
        _watcher.EnableRaisingEvents = true;
    }

    public static PidFile Watch(string directory, string name) => new(directory, name);

    public async Task<int> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
        {
            await _written.Task.WaitAsync(cancellationToken);
        }

        var text = await File.ReadAllTextAsync(_path, cancellationToken);
        return int.Parse(text.Trim(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public void Dispose() => _watcher.Dispose();

    private void OnChanged(object sender, FileSystemEventArgs e)
    {
        if (string.Equals(e.FullPath, _path, StringComparison.Ordinal))
        {
            _written.TrySetResult();
        }
    }
}
