using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SmartBudget.Desktop.ViewModels;

public enum NavActionKind
{
    Dashboard,
    Account,
    Import,
    Recurring,
    Categories,
    Budgets,
}

public abstract class NavEntryViewModel : ViewModelBase;

public sealed class NavHeaderViewModel(string text) : NavEntryViewModel
{
    public string Text { get; } = text;
}

public sealed partial class NavItemViewModel : NavEntryViewModel
{
    public NavItemViewModel(string id, string text, NavActionKind? kind, object? payload, Func<NavItemViewModel, Task> onInvoke)
    {
        Id = id;
        Text = text;
        Kind = kind;
        Payload = payload;
        // Items without an action (Reports, Budgets, ...) are shown disabled until those features exist.
        InvokeCommand = new AsyncRelayCommand(() => onInvoke(this), () => kind is not null);
    }

    public string Id { get; }
    public string Text { get; }
    public NavActionKind? Kind { get; }
    public object? Payload { get; }
    public string? ToolTip => Kind is null ? "Coming soon" : null;

    public IAsyncRelayCommand InvokeCommand { get; }

    [ObservableProperty] private bool _isSelected;
}
