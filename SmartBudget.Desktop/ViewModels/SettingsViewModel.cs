using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application;
using SmartBudget.Desktop.Controls;
using SmartBudget.Desktop.Services;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>Appearance, where the data lives, and the app version.</summary>
public sealed partial class SettingsViewModel(AppSettings settings, ISettingsStore store, UpdateViewModel updates) : PageViewModel
{
    public override string Title => "Settings";

    public UpdateViewModel Updates { get; } = updates;
    public string DataDirectory => settings.DataDirectory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystem), nameof(IsLight), nameof(IsDark))]
    private string _theme = ThemeService.Names.Contains(settings.Theme) ? settings.Theme : "System";

    public bool IsSystem => Theme == "System";
    public bool IsLight => Theme == "Light";
    public bool IsDark => Theme == "Dark";

    [RelayCommand]
    private void SetTheme(string name)
    {
        Theme = name;
        ThemeService.Apply(name);
        settings.Theme = name;
        try
        {
            store.Save(settings);
        }
        catch (Exception ex)
        {
            AppLog.Error("Settings", "Could not save the theme", ex);
        }
    }
}
