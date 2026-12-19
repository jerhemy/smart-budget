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

/// <summary>Sample data for the design-system page (debug builds only).</summary>
public sealed class GalleryViewModel : PageViewModel
{
    public override string Title => "Design system";

    public IReadOnlyList<double> Trend { get; } = [1200, 1260, 1180, 1420, 1390, 1510, 1480, 1640, 1720, 1690, 1810, 1930];

    public IReadOnlyList<CashFlowPoint> CashFlow { get; } =
    [
        new("Jul", "July", 5200, 4100), new("Aug", "August", 5200, 4650), new("Sep", "September", 5600, 3900),
        new("Oct", "October", 5200, 5450), new("Nov", "November", 6100, 4300), new("Dec", "December", 5200, 3700),
    ];

    public IReadOnlyList<DonutSegment> Segments { get; } =
    [
        new("Housing", 1650, "Chart1Brush", "$1,650"), new("Groceries", 620, "Chart2Brush", "$620"),
        new("Transport", 310, "Chart3Brush", "$310"), new("Dining", 240, "Chart4Brush", "$240"),
        new("Other categories", 380, "ChartOtherBrush", "$380"),
    ];

    public DateOnly Today { get; } = DateOnly.FromDateTime(DateTime.Today);

    public IReadOnlyList<CalendarMark> Marks { get; } =
    [
        new(DateOnly.FromDateTime(DateTime.Today).AddDays(2), "Rent  -$1,650.00", false),
        new(DateOnly.FromDateTime(DateTime.Today).AddDays(6), "Paycheck  $2,600.00", true),
        new(DateOnly.FromDateTime(DateTime.Today).AddDays(6), "Internet  -$70.00", false),
        new(DateOnly.FromDateTime(DateTime.Today).AddDays(15), "Car insurance  -$118.00", false),
        new(DateOnly.FromDateTime(DateTime.Today).AddDays(20), "Paycheck  $2,600.00", true),
    ];
}
