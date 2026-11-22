using CommunityToolkit.Mvvm.ComponentModel;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>Data for one dark balance card on the dashboard (port of the WinForms BalanceCard control).</summary>
public sealed partial class BalanceCardViewModel(string title) : ViewModelBase
{
    public string Title { get; } = title;

    [ObservableProperty] private string _subtitle = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPositive), nameof(IsNegative))]
    private decimal _value;

    [ObservableProperty] private IReadOnlyList<double> _sparkline = [];

    [ObservableProperty] private string _footerText = string.Empty;
    [ObservableProperty] private bool _isFooterUp;
    [ObservableProperty] private bool _isFooterDown;

    /// <summary>Optional caveat shown under the value (e.g. "statements end …").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    private string? _note;

    public bool HasNote => !string.IsNullOrEmpty(Note);
    public bool IsPositive => Value > 0;
    public bool IsNegative => Value < 0;
}
