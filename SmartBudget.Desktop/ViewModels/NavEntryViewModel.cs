using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SmartBudget.Desktop.ViewModels;

public enum NavActionKind
{
    Dashboard,
    Reports,
    Accounts,
    CreditUtilization,
    Account,
    Import,
    Recurring,
    Categories,
    Budgets,
    Settings,
}

public abstract class NavEntryViewModel : ViewModelBase;

public sealed class NavHeaderViewModel(string text) : NavEntryViewModel
{
    public string Text { get; } = text;
}

public sealed partial class NavItemViewModel : NavEntryViewModel
{
    public NavItemViewModel(string id, string text, string icon, NavActionKind? kind, object? payload, Func<NavItemViewModel, Task> onInvoke)
    {
        Id = id;
        Text = text;
        Icon = icon;
        Kind = kind;
        Payload = payload;
        // Items without an action are shown disabled, with a "Soon" tag, until those features exist.
        InvokeCommand = new AsyncRelayCommand(() => onInvoke(this), () => kind is not null);
    }

    public string Id { get; }
    public string Text { get; }

    /// <summary>Icon resource name without the "Icon." prefix.</summary>
    public string Icon { get; }
    public NavActionKind? Kind { get; }
    public object? Payload { get; }
    public bool IsComingSoon => Kind is null;
    public string? ToolTip => Kind is null ? "Coming soon" : null;

    public IAsyncRelayCommand InvokeCommand { get; }

    [ObservableProperty] private bool _isSelected;
}
