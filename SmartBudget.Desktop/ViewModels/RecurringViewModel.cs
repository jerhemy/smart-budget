using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SmartBudget.Application.Recurring;
using SmartBudget.Application.Services;
using SmartBudget.Desktop.Services;
using SmartBudget.Infrastructure;

namespace SmartBudget.Desktop.ViewModels;

public sealed record AccountOption(long Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Detected recurring bills and income for one account (replaces RecurringTransactionsPage).</summary>
public sealed partial class RecurringViewModel(
    RecurringService recurring,
    IAccountRepository accounts,
    IDialogService dialogs) : PageViewModel
{
    private bool _suppressReload;

    public override string Title => "Recurring Transactions";

    public ObservableCollection<AccountOption> Accounts { get; } = [];
    public ObservableCollection<RecurringItemViewModel> Items { get; } = [];

    [ObservableProperty] private AccountOption? _selectedAccount;
    [ObservableProperty] private RecurringItemViewModel? _selectedItem;

    [ObservableProperty] private string _horizonText = string.Empty;
    [ObservableProperty] private decimal _monthlyIncome;
    [ObservableProperty] private decimal _monthlyBills;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNetPositive), nameof(IsNetNegative))]
    private decimal _monthlyNet;

    public bool IsNetPositive => MonthlyNet > 0;
    public bool IsNetNegative => MonthlyNet < 0;
    public bool HasItems => Items.Count > 0;

    public override async Task OnNavigatedToAsync(NavigationContext context)
    {
        var all = await accounts.GetAllAsync(CancellationToken.None);
        var previous = SelectedAccount?.Id;

        _suppressReload = true;
        Accounts.Clear();
        foreach (var a in all)
            Accounts.Add(new AccountOption(a.Id, a.Name));
        SelectedAccount =
            Accounts.FirstOrDefault(a => a.Id == context.AccountId) ??
            Accounts.FirstOrDefault(a => a.Id == previous) ??
            Accounts.FirstOrDefault();
        _suppressReload = false;

        await LoadAsync();
    }

    partial void OnSelectedAccountChanged(AccountOption? value)
    {
        if (!_suppressReload) _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        Items.Clear();
        SelectedItem = null;

        if (SelectedAccount is not { } account)
        {
            HorizonText = "Import a statement to detect recurring transactions.";
            UpdateSummary();
            return;
        }

        try
        {
            var snapshot = await recurring.GetSnapshotAsync(account.Id, CancellationToken.None);
            foreach (var s in snapshot.Series)
                Items.Add(new RecurringItemViewModel(s, snapshot.DataHorizon, OnIncludedChangedAsync));

            HorizonText = snapshot.DataHorizon is { } h
                ? $"Detected from the {RecurringService.LookbackMonths} months of transactions up to {h:MMMM d, yyyy}. " +
                  "Untick an item to leave it out of the balance forecast."
                : "No transactions yet. Import a statement to detect recurring transactions.";

            SelectedItem = Items.FirstOrDefault();
        }
        catch (Exception ex)
        {
            AppLog.Error("Recurring", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error detecting recurring transactions", ex.Message);
        }

        UpdateSummary();
    }

    private async Task OnIncludedChangedAsync(RecurringItemViewModel item, bool included)
    {
        if (SelectedAccount is not { } account) return;
        try
        {
            await recurring.SetIncludedAsync(account.Id, item.Key, included, CancellationToken.None);
        }
        catch (Exception ex)
        {
            AppLog.Error("Recurring", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error saving preference", ex.Message);
        }
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var used = Items.Where(i => i.IsForecast).ToArray();
        MonthlyIncome = used.Where(i => i.IsIncome).Sum(i => i.MonthlyEquivalent);
        MonthlyBills = -used.Where(i => !i.IsIncome).Sum(i => i.MonthlyEquivalent);
        MonthlyNet = MonthlyIncome - MonthlyBills;
        OnPropertyChanged(nameof(HasItems));
    }
}

public sealed partial class RecurringItemViewModel : ViewModelBase
{
    private readonly Func<RecurringItemViewModel, bool, Task> _onIncludedChanged;

    public RecurringItemViewModel(RecurringSeriesStatus status, DateOnly? horizon, Func<RecurringItemViewModel, bool, Task> onIncludedChanged)
    {
        Series = status.Series;
        IsActive = status.IsActive;
        _isIncluded = status.IsIncluded;
        _onIncludedChanged = onIncludedChanged;

        if (horizon is { } h && IsActive)
            NextDate = RecurringForecaster.Project(Series, h, h.AddMonths(4)).FirstOrDefault()?.Date;
    }

    public RecurringSeries Series { get; }
    public string Key => Series.Key;
    public string Name => Series.Name;
    public bool IsIncome => Series.Kind == RecurringKind.Income;
    public string KindText => IsIncome ? "Income" : "Bill";
    public decimal Amount => Series.AmountCents / 100m;
    public bool IsPositive => Amount > 0;
    public bool IsNegative => Amount < 0;
    public decimal MonthlyEquivalent => Series.MonthlyEquivalent;
    public int Count => Series.Count;
    public DateOnly LastSeen => Series.LastSeen;
    public string ConfidenceText => Series.Confidence.ToString("P0", CultureInfo.CurrentCulture);
    public string Explanation => Series.Explanation;

    /// <summary>Not seen recently (e.g. a cancelled subscription), so it isn't projected.</summary>
    public bool IsActive { get; }
    public string StatusText => IsActive ? "Active" : "Ended";
    public string? StatusTip => IsActive ? null : "Not seen recently, so it is not included in the forecast.";

    public DateOnly? NextDate { get; }
    public string NextDateText => NextDate?.ToString("MMM d, yyyy") ?? "—";

    public string ScheduleText => Series.Cadence switch
    {
        RecurringCadence.Weekly => "Weekly",
        RecurringCadence.Biweekly => "Every 2 weeks",
        RecurringCadence.Every3Weeks => "Every 3 weeks",
        RecurringCadence.Every4Weeks => "Every 4 weeks",
        RecurringCadence.SemiMonthly => $"Twice a month ({string.Join(" & ", Series.DaysOfMonth.Select(Ordinal))})",
        _ => Series.DaysOfMonth.Count > 0 ? $"Monthly (around the {Ordinal(Series.DaysOfMonth[0])})" : "Monthly",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsForecast))]
    private bool _isIncluded;

    public bool IsForecast => IsActive && IsIncluded;

    partial void OnIsIncludedChanged(bool value) => _ = _onIncludedChanged(this, value);

    private static string Ordinal(int n) => n + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch
    {
        1 => "st",
        2 => "nd",
        3 => "rd",
        _ => "th",
    });
}
