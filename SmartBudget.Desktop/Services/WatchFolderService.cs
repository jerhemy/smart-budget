using SmartBudget.Application;
using SmartBudget.Application.Abstractions;
using SmartBudget.Application.Services;

namespace SmartBudget.Desktop.Services;

/// <summary>
/// Runs <see cref="WatchFolderProcessor"/> against the configured folder: straight away when a file
/// appears, and on a slow poll as a fallback (file-system events can be missed, and a file that was
/// still being written needs a second look).
/// </summary>
public sealed class WatchFolderService(
    AppSettings settings,
    ISettingsStore store,
    IStatementImportService importService) : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(750);

    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private FileSystemWatcher? _watcher;

    /// <summary>
    /// Raised on a background thread after every scan: the scan, or null and an error message
    /// when the folder itself could not be read.
    /// </summary>
    public event Action<WatchFolderScan?, string?>? Updated;

    public string? Folder => string.IsNullOrWhiteSpace(settings.WatchFolder) ? null : settings.WatchFolder;

    public WatchedFileAction Action => settings.WatchFolderAction;

    public void Configure(string? folder, WatchedFileAction action)
    {
        var folderChanged = !string.Equals(folder, Folder, StringComparison.OrdinalIgnoreCase);
        settings.WatchFolder = string.IsNullOrWhiteSpace(folder) ? null : folder;
        settings.WatchFolderAction = action;
        store.Save(settings);
        if (folderChanged) Start();
    }

    /// <summary>Starts (or restarts) watching the configured folder; does nothing when none is set.</summary>
    public void Start()
    {
        lock (_gate)
        {
            Stop();
            if (Folder is not { } folder) return;

            var cts = _cts = new CancellationTokenSource();
            var signal = new SemaphoreSlim(0, 1);

            void Wake(object? sender, FileSystemEventArgs e)
            {
                try { signal.Release(); }
                catch (SemaphoreFullException) { /* a scan is already queued */ }
                catch (ObjectDisposedException) { /* stopping */ }
            }

            try
            {
                var watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                watcher.Created += Wake;
                watcher.Changed += Wake;
                watcher.Deleted += Wake;
                watcher.Renamed += Wake;
                watcher.EnableRaisingEvents = true;
                _watcher = watcher;
            }
            catch (Exception ex)
            {
                // Missing folder, unsupported file system… the poll below still covers it.
                AppLog.Warn("WatchFolder", $"File-system events unavailable for {folder}; polling only", ex);
            }

            AppLog.Info("WatchFolder", $"Watching {folder}");
            _ = Task.Run(() => RunAsync(folder, signal, cts.Token));
        }
    }

    private async Task RunAsync(string folder, SemaphoreSlim signal, CancellationToken ct)
    {
        var processor = new WatchFolderProcessor(importService);
        try
        {
            while (true)
            {
                try
                {
                    var scan = await processor.ScanAsync(folder, settings.WatchFolderAction, ct);
                    foreach (var file in scan.Imported)
                        AppLog.Info("WatchFolder", $"Imported {file.FileName}: {file.Inserted} new, {file.SkippedAsDuplicate} duplicate");
                    Updated?.Invoke(scan, null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    AppLog.Warn("WatchFolder", "Scan failed", ex);
                    Updated?.Invoke(null, ex.Message);
                }

                if (await signal.WaitAsync(PollInterval, ct))
                    await Task.Delay(Debounce, ct); // let a burst of events (and the write itself) settle
            }
        }
        catch (OperationCanceledException)
        {
            // stopped
        }
    }

    private void Stop()
    {
        _watcher?.Dispose();
        _watcher = null;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        lock (_gate) Stop();
    }
}
