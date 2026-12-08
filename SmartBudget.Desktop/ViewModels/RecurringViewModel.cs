using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveAmountCommand), nameof(ResetAmountCommand))]
    private RecurringItemViewModel? _selectedItem;

    [ObservableProperty] private string _amountMessage = string.Empty;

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

    partial void OnSelectedItemChanged(RecurringItemViewModel? value) => AmountMessage = value?.AmountStatusText ?? string.Empty;

    private async Task LoadAsync(string? selectKey = null)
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
                  "Untick an item to leave it out of the balance forecast, or select it to change the amount it is forecast at."
                : "No transactions yet. Import a statement to detect recurring transactions.";

            SelectedItem = Items.FirstOrDefault(i => i.Key == selectKey) ?? Items.FirstOrDefault();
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

    private bool CanEditAmount() => SelectedItem is { IsActive: true };

    /// <summary>Forecast future occurrences of the selected series at the amount typed in.</summary>
    [RelayCommand(CanExecute = nameof(CanEditAmount))]
    private async Task SaveAmountAsync()
    {
        if (SelectedItem is not { } item || SelectedAccount is not { } account) return;

        var text = item.AmountText.Trim();
        if (!decimal.TryParse(text, NumberStyles.Currency, CultureInfo.CurrentCulture, out var amount) || amount < 0)
        {
            AmountMessage = $"\"{text}\" isn't a valid amount. Enter it without a minus sign, e.g. 54.99.";
            return;
        }
        if (amount == 0)
        {
            AmountMessage = "To stop forecasting this item, untick it in the list instead.";
            return;
        }

        var cents = (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
        var signed = item.IsIncome ? cents : -cents;
        // Typing the detected amount back in is the same as going back to it.
        await SetAmountOverrideAsync(account, item, signed == item.DetectedAmountCents ? null : signed);
    }

    /// <summary>Go back to forecasting the selected series at its detected amount.</summary>
    [RelayCommand(CanExecute = nameof(CanEditAmount))]
    private async Task ResetAmountAsync()
    {
        if (SelectedItem is not { } item || SelectedAccount is not { } account) return;
        await SetAmountOverrideAsync(account, item, null);
    }

    private async Task SetAmountOverrideAsync(AccountOption account, RecurringItemViewModel item, long? amountCents)
    {
        try
        {
            await recurring.SetAmountOverrideAsync(account.Id, item.Key, amountCents, CancellationToken.None);
        }
        catch (Exception ex)
        {
            AppLog.Error("Recurring", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error saving amount", ex.Message);
            return;
        }
        // Reload so the next date, monthly totals and status text all reflect the new amount.
        await LoadAsync(item.Key);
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
        DetectedAmountCents = status.DetectedAmountCents;
        IsAmountOverridden = status.IsAmountOverridden;
        _amountText = Math.Abs(Amount).ToString("0.00", CultureInfo.CurrentCulture);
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

    /// <summary>Typical amount the detectors found; <see cref="Amount"/> differs when the user set their own.</summary>
    public long DetectedAmountCents { get; }
    public decimal DetectedAmount => DetectedAmountCents / 100m;
    public bool IsAmountOverridden { get; }
    public string? AmountTip => IsAmountOverridden ? $"Amount set by you. Detected: {Math.Abs(DetectedAmount):C}" : null;

    /// <summary>What the user types in the amount box: always positive, the sign comes from Bill/Income.</summary>
    [ObservableProperty] private string _amountText;

    public string AmountStatusText =>
        !IsActive ? "This item has ended, so it isn't forecast and its amount can't be changed."
        : IsAmountOverridden ? $"Forecast at {Math.Abs(Amount):C}, set by you. Detected typical amount: {Math.Abs(DetectedAmount):C}. Imported transactions are not changed."
        : "Detected typical amount. Change it to forecast future occurrences at a different amount; imported transactions are not changed.";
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
