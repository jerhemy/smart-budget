using System.Globalization;
using SmartBudget.Application.Abstractions;

namespace SmartBudget.Application.Services;

/// <summary>What happens to a watched file once it has been imported.</summary>
public enum WatchedFileAction
{
    MoveToProcessed,
    Delete,
}

public sealed record WatchedFileImport(string FileName, int Inserted, int SkippedAsDuplicate);

/// <summary>A file that was left untouched in the watch folder, and why.</summary>
public sealed record WatchedFileProblem(string FilePath, string Message)
{
    public string FileName => Path.GetFileName(FilePath);
}

/// <param name="Imported">Files imported by this scan.</param>
/// <param name="Problems">Every file currently in the folder that could not be handled (not just new ones).</param>
public sealed record WatchFolderScan(
    IReadOnlyList<WatchedFileImport> Imported,
    IReadOnlyList<WatchedFileProblem> Problems);

/// <summary>
/// Imports the statement files found in a folder. A file that imports is moved to a
/// "Processed" subfolder or deleted; one that does not is left exactly where it is and reported.
/// Keeps state between scans so a bad file is tried once, not on every scan.
/// </summary>
/// <param name="now">Clock used to stamp processed files; the system clock when omitted.</param>
public sealed class WatchFolderProcessor(IStatementImportService importService, Func<DateTime>? now = null)
{
    public const string ProcessedFolderName = "Processed";

    // Browsers write to a temporary name and rename when the download completes.
    private static readonly HashSet<string> InProgressExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".crdownload", ".part", ".partial", ".download", ".opdownload", ".tmp",
    };

    private readonly Dictionary<string, Reported> _reported = new(StringComparer.OrdinalIgnoreCase);

    private sealed record Reported(long Length, DateTime LastWriteUtc, WatchedFileProblem Problem);

    public async Task<WatchFolderScan> ScanAsync(string folder, WatchedFileAction action, CancellationToken ct)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"Watch folder not found: {folder}");

        var files = new DirectoryInfo(folder).EnumerateFiles()
            .Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
            .Where(f => !InProgressExtensions.Contains(f.Extension))
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // A file the user removed (or fixed and renamed) is no longer a problem.
        var present = files.Select(f => f.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _reported.Keys.Where(k => !present.Contains(k)).ToList())
            _reported.Remove(gone);

        var imported = new List<WatchedFileImport>();

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var path = file.FullName;

            // Already reported and unchanged since: leave it alone.
            if (_reported.TryGetValue(path, out var seen) &&
                seen.Length == file.Length && seen.LastWriteUtc == file.LastWriteTimeUtc)
                continue;

            if (!IsReadable(path))
                continue; // still being written or copied; the next scan picks it up

            try
            {
                var result = await importService.ImportStatementAsync(path);
                imported.Add(new WatchedFileImport(file.Name, result.Inserted, result.SkippedAsDuplicate));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Report(file, ex.Message);
                continue;
            }

            try
            {
                if (action == WatchedFileAction.Delete)
                    File.Delete(path);
                else
                    MoveToProcessed(folder, path);
                _reported.Remove(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var verb = action == WatchedFileAction.Delete ? "deleted" : "moved";
                Report(file, $"Imported, but the file could not be {verb}: {ex.Message}");
            }
        }

        return new WatchFolderScan(imported, _reported.Values.Select(r => r.Problem).ToList());
    }

    private void Report(FileInfo file, string message) =>
        _reported[file.FullName] = new Reported(file.Length, file.LastWriteTimeUtc,
            new WatchedFileProblem(file.FullName, message));

    private static bool IsReadable(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Banks reuse download names ("activity.qfx"), so the processed copy carries the time it was imported:
    /// "activity 2026-12-19 141502.qfx". The next download of the same name can never collide with it.
    /// </summary>
    private void MoveToProcessed(string folder, string path)
    {
        var target = Path.Combine(folder, ProcessedFolderName);
        Directory.CreateDirectory(target);

        var stamp = (now?.Invoke() ?? DateTime.Now).ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture);
        var name = $"{Path.GetFileNameWithoutExtension(path)} {stamp}";
        var ext = Path.GetExtension(path);
        var destination = Path.Combine(target, name + ext);
        for (var n = 2; File.Exists(destination); n++)
            destination = Path.Combine(target, $"{name} ({n}){ext}");

        File.Move(path, destination);
    }
}
