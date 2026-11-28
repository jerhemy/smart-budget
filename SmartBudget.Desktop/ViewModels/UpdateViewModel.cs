using System.Diagnostics;
using System.Reflection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Desktop.Services;
using Velopack;
using Velopack.Sources;

namespace SmartBudget.Desktop.ViewModels;

public enum UpdateState { None, Available, Downloading, Failed }

/// <summary>
/// The update notice at the bottom of the side navigation. Checks the GitHub releases for a newer
/// build of this platform's package and, when the user agrees, downloads it, closes the app,
/// applies it and restarts. Only installed builds (packaged with Velopack) can update; a build run
/// from source never checks. The database and settings live outside the install folder, so an
/// update never touches them.
/// </summary>
public sealed partial class UpdateViewModel : ViewModelBase, IDisposable
{
    public const string RepositoryUrl = "https://github.com/jerhemy/smart-budget";

    /// <summary>Points the updater at a local folder or URL of packages instead of GitHub, for trying updates out.</summary>
    public const string SourceOverrideVariable = "SMARTBUDGET_UPDATE_SOURCE";

    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);

    private readonly IDialogService _dialogs;
    private readonly UpdateManager _manager;
    private readonly string _source;
    private readonly CancellationTokenSource _lifetime = new();
    private UpdateInfo? _update;

    public UpdateViewModel(IDialogService dialogs)
    {
        _dialogs = dialogs;
        var overrideSource = Environment.GetEnvironmentVariable(SourceOverrideVariable);
        _source = string.IsNullOrWhiteSpace(overrideSource) ? RepositoryUrl : overrideSource;
        _manager = string.IsNullOrWhiteSpace(overrideSource)
            ? new UpdateManager(new GithubSource(RepositoryUrl, accessToken: null, prerelease: false))
            : new UpdateManager(overrideSource);
        IsInstalled = _manager.IsInstalled;
        CurrentVersion = IsInstalled && _manager.CurrentVersion is { } installed
            ? installed.ToString()
            : AssemblyVersion();
    }

    /// <summary>Set by the app: closes it the normal way, so shutdown handlers run.</summary>
    public Action? Shutdown { get; set; }

    public bool IsInstalled { get; }

    public string CurrentVersion { get; }

    public string VersionText => $"v{CurrentVersion}";

    public string VersionTip => IsInstalled
        ? "Checks GitHub for new releases every few hours."
        : "Not an installed build, so it doesn't check for updates.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice), nameof(CanUpdate), nameof(IsDownloading), nameof(IsFailed),
        nameof(AvailableText), nameof(UpdateButtonText))]
    private UpdateState _state;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AvailableText))]
    private string? _availableVersion;

    [ObservableProperty]
    private int _progress;

    [ObservableProperty]
    private string? _error;

    public bool HasNotice => State is not UpdateState.None;

    /// <summary>An update is known and nothing is downloading (a failed attempt can be retried).</summary>
    public bool CanUpdate => State is UpdateState.Available or UpdateState.Failed;

    public bool IsDownloading => State is UpdateState.Downloading;

    public bool IsFailed => State is UpdateState.Failed;

    public string AvailableText => State is UpdateState.Failed
        ? $"Couldn't install v{AvailableVersion}"
        : $"Update available: v{AvailableVersion}";

    public string UpdateButtonText => State is UpdateState.Failed ? "Try again" : "Update and restart";

    /// <summary>Checks shortly after startup, then every few hours, until the app closes.</summary>
    public async Task RunAsync()
    {
        AppLog.Info("Update", IsInstalled
            ? $"Installed build v{CurrentVersion}; checking {_source} for updates"
            : $"Build v{CurrentVersion} is not installed; update checks are off");
        if (!IsInstalled) return;
        try
        {
            await Task.Delay(FirstCheckDelay, _lifetime.Token);
            using var timer = new PeriodicTimer(CheckInterval);
            do
            {
                await CheckAsync();
            }
            while (await timer.WaitForNextTickAsync(_lifetime.Token));
        }
        catch (OperationCanceledException)
        {
            // App is closing.
        }
    }

    private async Task CheckAsync()
    {
        if (State is UpdateState.Downloading) return;
        try
        {
            var update = await _manager.CheckForUpdatesAsync();
            if (update is null) return;
            _update = update;
            AvailableVersion = update.TargetFullRelease.Version.ToString();
            State = UpdateState.Available;
            Error = null;
            AppLog.Info("Update", $"Update available: v{AvailableVersion}");
        }
        catch (Exception ex)
        {
            // Offline, rate-limited or GitHub is down: stay quiet and try again next time.
            AppLog.Warn("Update", $"Update check failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task UpdateAsync()
    {
        if (_update is not { } update || State is UpdateState.Downloading) return;

        if (!await _dialogs.ConfirmAsync(
                "Update and restart?",
                $"Download version {AvailableVersion} and restart SmartBudget? Unsaved changes in open dialogs will be lost."))
        {
            return;
        }

        State = UpdateState.Downloading;
        Progress = 0;
        Error = null;
        try
        {
            AppLog.Info("Update", $"Downloading v{AvailableVersion}");
            await _manager.DownloadUpdatesAsync(
                update,
                percent => Dispatcher.UIThread.Post(() => Progress = percent),
                _lifetime.Token);

            // The updater waits for this process to exit, swaps in the new version and starts it again.
            AppLog.Info("Update", $"Restarting to apply v{AvailableVersion}");
            _manager.WaitExitThenApplyUpdates(update.TargetFullRelease, silent: false, restart: true);
            if (Shutdown is { } shutdown) shutdown();
            else _manager.ApplyUpdatesAndRestart(update.TargetFullRelease);
        }
        catch (OperationCanceledException)
        {
            // App is closing.
        }
        catch (Exception ex)
        {
            AppLog.Error("Update", "Update failed", ex);
            Error = ex.Message;
            State = UpdateState.Failed;
        }
    }

    [RelayCommand]
    private void OpenReleaseNotes()
    {
        if (AvailableVersion is null) return;
        try
        {
            Process.Start(new ProcessStartInfo($"{RepositoryUrl}/releases/tag/v{AvailableVersion}") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Warn("Update", "Couldn't open release notes", ex);
        }
    }

    private static string AssemblyVersion()
    {
        var version = typeof(UpdateViewModel).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        // Drop the "+<commit>" build metadata the SDK appends.
        var plus = version.IndexOf('+');
        return plus < 0 ? version : version[..plus];
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
