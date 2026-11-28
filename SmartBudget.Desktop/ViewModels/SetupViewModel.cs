using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application;
using SmartBudget.Desktop.Services;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>First-run wizard: choose the folder that holds smartbudget.db.</summary>
public sealed partial class SetupViewModel : ViewModelBase
{
    private readonly AppSettings? _existing;
    private readonly ISettingsStore _store;
    private readonly IDialogService _dialogs;

    public SetupViewModel(AppSettings? existing, ISettingsStore store, IDialogService dialogs)
    {
        _existing = existing;
        _store = store;
        _dialogs = dialogs;
        _dataDirectory = existing?.DataDirectory is { Length: > 0 } dir ? dir : AppSettings.DefaultDataDirectory;
    }

    /// <summary>Raised with true when settings were saved, false when the user cancelled.</summary>
    public event Action<bool>? Completed;

    [ObservableProperty] private string _dataDirectory;
    [ObservableProperty] private string _error = string.Empty;

    [RelayCommand]
    private async Task BrowseAsync()
    {
        var path = await _dialogs.PickFolderAsync("Select a folder for the SmartBudget database", DataDirectory);
        if (path is null) return;
        DataDirectory = path;
        Error = string.Empty;
    }

    [RelayCommand]
    private void Save()
    {
        var path = DataDirectory.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            Error = "Please select a folder for the database.";
            return;
        }

        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception ex)
        {
            AppLog.Error("Setup", "Caught exception", ex);
            Error = $"Cannot create folder: {ex.Message}";
            return;
        }

        var settings = _existing ?? new AppSettings();
        settings.DataDirectory = path;
        _store.Save(settings);
        Completed?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel() => Completed?.Invoke(false);
}
