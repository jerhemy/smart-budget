using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application.Services;
using SmartBudget.Desktop.Services;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>
/// The watch folder as the UI sees it: its settings (shown on the Import page) and the
/// alert banner the shell shows above every page.
/// </summary>
public sealed partial class WatchFolderViewModel : ViewModelBase
{
    private const int MaxActivity = 50;

    private readonly WatchFolderService _service;
    private readonly IDialogService _dialogs;
    private readonly IAppStateStore _appState;
    private bool _dismissed;

    public WatchFolderViewModel(WatchFolderService service, IDialogService dialogs, IAppStateStore appState)
    {
        _service = service;
        _dialogs = dialogs;
        _appState = appState;
        _folder = service.Folder;
        _actionIndex = (int)service.Action;

        service.Updated += (scan, error) => Dispatcher.UIThread.Post(() => Apply(scan, error));
    }

    /// <summary>Raised (on the UI thread) after files were imported, so open pages can refresh.</summary>
    public event Action? Imported;

    /// <summary>Files left untouched in the watch folder because they could not be imported.</summary>
    public ObservableCollection<WatchedFileProblem> Problems { get; } = [];

    /// <summary>Newest first.</summary>
    public ObservableCollection<string> Activity { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWatching), nameof(FolderText))]
    private string? _folder;

    /// <summary>Index into <see cref="WatchedFileAction"/>, for the combo box.</summary>
    [ObservableProperty] private int _actionIndex;

    [ObservableProperty] private string _notice = string.Empty;
    [ObservableProperty] private string _folderError = string.Empty;

    public bool IsWatching => Folder is not null;
    public string FolderText => Folder ?? "Not watching a folder.";

    public bool HasProblems => Problems.Count > 0;
    public bool HasNotice => Notice.Length > 0;
    public bool HasFolderError => FolderError.Length > 0;
    public bool HasActivity => Activity.Count > 0;
    public bool ShowBanner => !_dismissed && (HasProblems || HasNotice || HasFolderError);

    public string ProblemsTitle => Problems.Count == 1
        ? "1 file in the watch folder couldn't be imported and was left where it is:"
        : $"{Problems.Count} files in the watch folder couldn't be imported and were left where they are:";

    public void Start() => _service.Start();

    partial void OnActionIndexChanged(int value)
    {
        if (value >= 0) _service.Configure(Folder, (WatchedFileAction)value);
    }

    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
        var path = await _dialogs.PickFolderAsync("Select a folder to watch for statements", Folder);
        if (path is null) return;
        SetFolder(path);
    }

    [RelayCommand]
    private void StopWatching() => SetFolder(null);

    [RelayCommand]
    private void Dismiss()
    {
        _dismissed = true;
        Notice = string.Empty;
        RaiseBannerChanged();
    }

    private void SetFolder(string? path)
    {
        Folder = path;
        Problems.Clear();
        Notice = FolderError = string.Empty;
        _service.Configure(path, (WatchedFileAction)Math.Max(ActionIndex, 0));
        RaiseBannerChanged();
    }

    private void Apply(WatchFolderScan? scan, string? error)
    {
        if (Folder is null) return; // a scan that finished after watching was switched off

        if ((error ?? string.Empty) != FolderError)
        {
            FolderError = error ?? string.Empty;
            if (error is not null)
            {
                _dismissed = false;
                Log(error);
            }
        }

        if (scan is not null)
        {
            if (scan.Imported.Count > 0)
            {
                foreach (var file in scan.Imported)
                    Log($"Imported {file.FileName}: {Describe(file.Inserted, file.SkippedAsDuplicate)}.");

                Notice = scan.Imported.Count == 1
                    ? $"Imported {scan.Imported[0].FileName} from the watch folder: " +
                      $"{Describe(scan.Imported[0].Inserted, scan.Imported[0].SkippedAsDuplicate)}."
                    : $"Imported {scan.Imported.Count} files from the watch folder: " +
                      $"{Describe(scan.Imported.Sum(f => f.Inserted), scan.Imported.Sum(f => f.SkippedAsDuplicate))}.";
                _dismissed = false;

                _appState.NotifyAccountsChanged();
                Imported?.Invoke();
            }

            // Only a problem the user hasn't seen yet brings a dismissed banner back.
            var known = Problems.ToHashSet();
            foreach (var problem in scan.Problems.Where(p => !known.Contains(p)))
            {
                _dismissed = false;
                Log($"Could not import {problem.FileName}: {problem.Message}");
            }

            if (!Problems.SequenceEqual(scan.Problems))
            {
                Problems.Clear();
                foreach (var problem in scan.Problems)
                    Problems.Add(problem);
            }
        }

        RaiseBannerChanged();
    }

    private static string Describe(int inserted, int skipped) =>
        $"{inserted} new transaction{(inserted == 1 ? "" : "s")}, {skipped} duplicate{(skipped == 1 ? "" : "s")} skipped";

    private void Log(string message)
    {
        Activity.Insert(0, $"{DateTime.Now:t}  {message}");
        while (Activity.Count > MaxActivity)
            Activity.RemoveAt(Activity.Count - 1);
    }

    private void RaiseBannerChanged()
    {
        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(HasFolderError));
        OnPropertyChanged(nameof(HasActivity));
        OnPropertyChanged(nameof(ProblemsTitle));
        OnPropertyChanged(nameof(ShowBanner));
    }
}
