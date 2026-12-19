using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application.Dashboard;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>Every account in one place: balance, recent trend, statement coverage, and a year of balance history or forecast.</summary>
public sealed partial class AccountsViewModel(DashboardService dashboard, INavigator navigator) : PageViewModel
{
    public override string Title => "Accounts";

    /// <summary>Bank accounts first, then credit cards.</summary>
    public ObservableCollection<AccountItemViewModel> Accounts { get; } = [];
    public ObservableCollection<BalanceTrendItemViewModel> BalanceTrends { get; } = [];

    /// <summary>Under the title: how many accounts, cash held, and what is owed on cards.</summary>
    [ObservableProperty] private string _summary = string.Empty;
    [ObservableProperty] private string _accountsSubtitle = string.Empty;

    /// <summary>Balance charts show the next 12 months (forecast) instead of the past 12.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBalanceHistory), nameof(BalanceTrendSubtitle))]
    private bool _showBalanceForecast = true;

    public bool ShowBalanceHistory => !ShowBalanceForecast;
    public bool HasBalanceTrends => BalanceTrends.Count > 0;

    public string BalanceTrendSubtitle => ShowBalanceForecast
        ? "Next 12 months, from your recurring bills and deposits"
        : "Past 12 months, day by day";

    partial void OnShowBalanceForecastChanged(bool value)
    {
        foreach (var t in BalanceTrends) t.Show(value);
    }

    public override async Task OnNavigatedToAsync(NavigationContext context)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var s = await dashboard.GetAsync(today, CancellationToken.None);
        var c = CultureInfo.CurrentCulture;
        string Whole(long cents) => (cents / 100m).ToString("C0", c);

        var banks = s.Accounts.Where(a => !a.IsCreditCard).ToArray();
        var cards = s.Accounts.Where(a => a.IsCreditCard).ToArray();
        var owed = -cards.Sum(a => a.BalanceCents);

        var parts = new List<string>();
        if (banks.Length > 0) parts.Add($"{Count(banks.Length, "bank account")} holding {Whole(banks.Sum(a => a.BalanceCents))}");
        if (cards.Length > 0)
            parts.Add($"{Count(cards.Length, "credit card")} " + (owed >= 0 ? $"owing {Whole(owed)}" : $"in credit by {Whole(-owed)}"));
        Summary = parts.Count == 0 ? "No accounts yet" : string.Join("  •  ", parts);
        AccountsSubtitle = cards.Length == 0
            ? "Balance today  •  6-month trend to last statement"
            : "Bank accounts, then credit cards  •  6-month trend to last statement";

        Reset(Accounts, banks.Concat(cards).Select(a => new AccountItemViewModel(a, today, OpenAccountAsync)));

        // Charts in the same order as the list above.
        var order = banks.Concat(cards).Select((a, i) => (a.Id, i)).ToDictionary(x => x.Id, x => x.i);
        Reset(BalanceTrends, s.BalanceTrends
            .OrderBy(t => order.GetValueOrDefault(t.AccountId, int.MaxValue))
            .Select(t => new BalanceTrendItemViewModel(t, ShowBalanceForecast, OpenAccountAsync)));
        OnPropertyChanged(nameof(HasBalanceTrends));
    }

    [RelayCommand]
    private void SetShowBalanceForecast(string value) => ShowBalanceForecast = bool.Parse(value);

    [RelayCommand]
    private Task OpenImportAsync() => navigator.NavigateToAsync(PageKey.Import, new NavigationContext());

    private Task OpenAccountAsync(long accountId) =>
        navigator.NavigateToAsync(PageKey.Transactions, new NavigationContext(AccountId: accountId));

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

    private static void Reset<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }
}
