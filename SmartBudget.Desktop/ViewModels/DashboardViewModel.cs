using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application.Dashboard;
using SmartBudget.Desktop.Controls;

namespace SmartBudget.Desktop.ViewModels;

public sealed partial class DashboardViewModel(DashboardService dashboard, INavigator navigator) : PageViewModel
{
    public const int HeadlineDays = 30;
    private const int MaxUpcoming = 8;

    public override string Title => "Dashboard";

    // ---- Hero row ----
    public BalanceCardViewModel CurrentCard { get; } = new("Current Balance");
    public BalanceCardViewModel ForecastCard { get; } = new($"Projected Balance in {HeadlineDays} Days");

    [ObservableProperty] private string _periodTitle = string.Empty;
    [ObservableProperty] private string _periodSubtitle = string.Empty;
    [ObservableProperty] private decimal _periodIncome;
    [ObservableProperty] private decimal _periodSpending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPeriodNetPositive), nameof(IsPeriodNetNegative))]
    private decimal _periodNet;

    [ObservableProperty] private string _incomeChangeText = string.Empty;
    [ObservableProperty] private string _spendingChangeText = string.Empty;
    [ObservableProperty] private string _savingsRateText = string.Empty;

    /// <summary>Recurring deposits still expected this month; empty when there are none.</summary>
    [ObservableProperty] private bool _hasExpectedIncome;
    [ObservableProperty] private string _expectedIncomeText = string.Empty;
    [ObservableProperty] private string _expectedByText = string.Empty;
    [ObservableProperty] private string? _expectedIncomeTip;

    /// <summary>Net once the expected deposits arrive, shown beside the net so far.</summary>
    [ObservableProperty] private string _projectedNetText = string.Empty;
    [ObservableProperty] private bool _isProjectedNetPositive;
    [ObservableProperty] private bool _isProjectedNetNegative;

    public bool IsPeriodNetPositive => PeriodNet > 0;
    public bool IsPeriodNetNegative => PeriodNet < 0;

    // ---- Headline tiles ----
    [ObservableProperty] private string _todayText = string.Empty;
    [ObservableProperty] private Tone _netTone;

    /// <summary>More income than last period is good; more spending is not.</summary>
    [ObservableProperty] private Tone _incomeChangeTone;
    [ObservableProperty] private Tone _spendingChangeTone;

    /// <summary>Every forecast bill and deposit in the next few weeks, for the mini calendar.</summary>
    [ObservableProperty] private IReadOnlyList<CalendarMark> _upcomingMarks = [];
    [ObservableProperty] private DateOnly _today = DateOnly.FromDateTime(DateTime.Today);

    /// <summary>Shown under the page title when "this month" is not the calendar month (stale statements).</summary>
    [ObservableProperty] private string? _referenceNote;

    // ---- Cash flow ----
    [ObservableProperty] private IReadOnlyList<CashFlowPoint> _cashFlow = [];
    public ObservableCollection<CashFlowRowViewModel> CashFlowRows { get; } = [];
    [ObservableProperty] private bool _showCashFlowTable;
    [ObservableProperty] private string _cashFlowSummary = string.Empty;
    [ObservableProperty] private string _balanceBreakdown = string.Empty;
    [ObservableProperty] private string _accountsSubtitle = "Balance today";
    [ObservableProperty] private bool _hasCashFlow;
    [ObservableProperty] private bool _isFirstRun;
    [ObservableProperty] private string _transfersNote = string.Empty;

    // ---- Panels ----
    public ObservableCollection<InsightItemViewModel> Insights { get; } = [];
    public ObservableCollection<UpcomingItemViewModel> Upcoming { get; } = [];
    public ObservableCollection<AccountItemViewModel> Accounts { get; } = [];

    [ObservableProperty] private string _upcomingSummary = string.Empty;
    [ObservableProperty] private string _upcomingMore = string.Empty;

    public bool HasInsights => Insights.Count > 0;
    public bool HasUpcoming => Upcoming.Count > 0;

    public override async Task OnNavigatedToAsync(NavigationContext context)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var s = await dashboard.GetAsync(today, CancellationToken.None);
        var c = CultureInfo.CurrentCulture;
        string Money(long cents, string format = "C") => (cents / 100m).ToString(format, c);

        Today = today;
        TodayText = today.ToString("dddd, MMMM d", c);

        // Current balance card
        var history = s.BalanceHistoryCents;
        CurrentCard.Value = s.TotalBalanceCents / 100m;
        CurrentCard.Sparkline = history.Select(v => v / 100.0).ToArray();
        CurrentCard.Subtitle = $"{AccountsText(s.Accounts.Where(a => !a.IsCreditCard).ToArray())}  •  As of {today.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
        var delta = history[^1] - history[^2];
        CurrentCard.FooterText = delta == 0 ? "No change this month" : $"{(delta > 0 ? "▲" : "▼")} {Money(Math.Abs(delta))} since {today:MMM} 1";
        CurrentCard.IsFooterUp = delta > 0;
        CurrentCard.IsFooterDown = delta < 0;

        // The headline is money in bank accounts only; what is owed on cards is named beside it, not subtracted.
        var cards = s.Accounts.Where(a => a.IsCreditCard).ToArray();
        var owed = -cards.Sum(a => a.BalanceCents);
        AccountsSubtitle = cards.Length == 0
            ? "Balance today"
            : "Bank accounts, then credit cards";
        BalanceBreakdown = cards.Length == 0
            ? string.Empty
            : "Bank accounts only  •  " +
              (owed >= 0 ? $"{Money(owed, "C0")} owed on cards not included" : $"{Money(-owed, "C0")} card credit not included");

        // Forecast card
        var daily = s.Forecast.DailyCents;
        var lowIndex = Enumerable.Range(0, daily.Count).MinBy(i => daily[i]);
        ForecastCard.Value = daily[HeadlineDays] / 100m;
        ForecastCard.Sparkline = daily.Select(v => v / 100.0).ToArray();
        ForecastCard.Subtitle = s.Forecast.RecurringCount == 0
            ? "No recurring transactions detected"
            : $"{s.Forecast.RecurringCount} recurring items  •  {today.AddDays(HeadlineDays).ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
        ForecastCard.FooterText = $"{DashboardService.ForecastDays}-day low {Money(daily[lowIndex])} on {today.AddDays(lowIndex):MMM d}";
        ForecastCard.IsFooterUp = false;
        ForecastCard.IsFooterDown = daily[lowIndex] < 0;
        ForecastCard.Note = s.Forecast.OldestStatementDate is { } oh && oh < today.AddDays(-7)
            ? $"Statements end {oh.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}; the gap is projected too."
            : null;

        // This month card
        var isCurrentMonth = s.ReferenceMonth == new DateOnly(today.Year, today.Month, 1);
        var prevLabel = s.PreviousPeriod.Start.ToString("MMM", c);
        PeriodTitle = s.ReferenceDate.ToString("MMMM yyyy", c);
        PeriodSubtitle = isCurrentMonth
            ? $"Month to date  •  vs {prevLabel} 1–{s.PreviousPeriod.End.Day}"
            : $"{s.ThisPeriod.Start:MMM d}–{s.ThisPeriod.End:MMM d}  •  vs {prevLabel} 1–{s.PreviousPeriod.End.Day}";
        PeriodIncome = s.ThisPeriod.IncomeCents / 100m;
        PeriodSpending = s.ThisPeriod.SpendingCents / 100m;
        PeriodNet = s.ThisPeriod.NetCents / 100m;
        IncomeChangeText = ChangeText(s.ThisPeriod.IncomeCents, s.PreviousPeriod.IncomeCents);
        SpendingChangeText = ChangeText(s.ThisPeriod.SpendingCents, s.PreviousPeriod.SpendingCents);
        SavingsRateText = s.ThisPeriod.SavingsRate is { } rate
            ? (rate >= 0 ? $"Kept {rate:P0} of income" : $"Overspent by {-rate:P0} of income")
            : "No income yet";

        NetTone = PeriodNet > 0 ? Tone.Positive : PeriodNet < 0 ? Tone.Negative : Tone.Neutral;
        IncomeChangeTone = ChangeTone(s.ThisPeriod.IncomeCents, s.PreviousPeriod.IncomeCents, moreIsGood: true);
        SpendingChangeTone = ChangeTone(s.ThisPeriod.SpendingCents, s.PreviousPeriod.SpendingCents, moreIsGood: false);

        // Deposits still expected this month, and what they would do to the net.
        var expected = s.ExpectedIncome;
        HasExpectedIncome = expected.TotalCents > 0;
        ExpectedIncomeText = "+" + Money(expected.TotalCents);
        ExpectedByText = $"by {expected.Through.ToString("MMM d", c)}";
        ProjectedNetText = HasExpectedIncome ? $"→ {Money(s.NetWithExpectedIncomeCents, "C0")}" : string.Empty;
        IsProjectedNetPositive = HasExpectedIncome && s.NetWithExpectedIncomeCents > 0;
        IsProjectedNetNegative = HasExpectedIncome && s.NetWithExpectedIncomeCents < 0;
        ExpectedIncomeTip = HasExpectedIncome
            ? "Recurring deposits forecast for the rest of the month, not yet in your statements:\n" +
              string.Join("\n", expected.Deposits.Select(d => $"{d.Date.ToString("MMM d", c)}  {d.Name}  {Money(d.AmountCents)}  ({d.AccountName})")) +
              $"\n\nThe arrow beside Net shows where the month lands ({Money(s.NetWithExpectedIncomeCents)}) if they arrive and nothing more is spent."
            : null;
        ReferenceNote = isCurrentMonth
            ? null
            : $"Your newest statement data is from {s.ReferenceDate:MMMM d, yyyy}, so monthly figures describe {s.ReferenceDate:MMMM yyyy}.";

        // Cash flow
        CashFlow = s.CashFlow
            .Select(m => new CashFlowPoint(
                m.Month.Month == 1 ? m.Month.ToString("MMM yy", c) : m.Month.ToString("MMM", c),
                m.Month.ToString("MMMM yyyy", c),
                m.IncomeCents / 100m, m.SpendingCents / 100m))
            .ToArray();
        Reset(CashFlowRows, s.CashFlow.Reverse().Select(m => new CashFlowRowViewModel(m)));
        var withData = s.CashFlow.Where(m => m.IncomeCents != 0 || m.SpendingCents != 0).ToArray();
        HasCashFlow = withData.Length > 0;
        IsFirstRun = s.Accounts.Count == 0;
        CashFlowSummary = withData.Length == 0
            ? "No transactions in the last 12 months."
            : $"Monthly average ({withData.Length} mo):  income {Money((long)withData.Average(m => m.IncomeCents), "C0")}  •  " +
              $"spending {Money((long)withData.Average(m => m.SpendingCents), "C0")}  •  net {Money((long)withData.Average(m => m.NetCents), "C0")}";
        TransfersNote = s.TransfersExcluded == 0
            ? string.Empty
            : $"{s.TransfersExcluded} transfers between your own accounts are excluded from income and spending.";

        // Panels
        Reset(Insights, s.Insights.Select(i => new InsightItemViewModel(i, OnInsightActionAsync)));

        Reset(Upcoming, s.Upcoming.Take(MaxUpcoming).Select(u => new UpcomingItemViewModel(u)));
        var bills = -s.Upcoming.Where(u => u.AmountCents < 0).Sum(u => u.AmountCents);
        var income = s.Upcoming.Where(u => u.AmountCents > 0).Sum(u => u.AmountCents);
        UpcomingSummary = $"Bills {Money(bills)}  •  Income {Money(income)}";
        UpcomingMore = s.Upcoming.Count > MaxUpcoming ? $"+ {s.Upcoming.Count - MaxUpcoming} more" : string.Empty;

        UpcomingMarks = s.Upcoming
            .Select(u => new CalendarMark(u.Date, $"{u.Name}  {Money(u.AmountCents)}", u.AmountCents > 0))
            .ToArray();
        Reset(Accounts, s.Accounts.OrderBy(a => a.IsCreditCard).Select(a => new AccountItemViewModel(a, today, OpenAccountAsync)));
        OnPropertyChanged(nameof(HasInsights));
        OnPropertyChanged(nameof(HasUpcoming));
    }

    [RelayCommand]
    private void ToggleCashFlowTable() => ShowCashFlowTable = !ShowCashFlowTable;

    [RelayCommand]
    private Task OpenRecurringAsync() => navigator.NavigateToAsync(PageKey.Recurring, new NavigationContext());

    [RelayCommand]
    private Task OpenAccountsAsync() => navigator.NavigateToAsync(PageKey.Accounts, new NavigationContext());

    [RelayCommand]
    private Task OpenImportAsync() => navigator.NavigateToAsync(PageKey.Import, new NavigationContext());

    private Task OpenAccountAsync(long accountId) =>
        navigator.NavigateToAsync(PageKey.Transactions, new NavigationContext(AccountId: accountId));

    private Task OnInsightActionAsync(Insight i) => i.Action switch
    {
        InsightAction.Import => navigator.NavigateToAsync(PageKey.Import, new NavigationContext()),
        InsightAction.Categories => navigator.NavigateToAsync(PageKey.Categories, new NavigationContext()),
        InsightAction.Budgets => navigator.NavigateToAsync(PageKey.Budgets, new NavigationContext()),
        InsightAction.Recurring => navigator.NavigateToAsync(PageKey.Recurring, new NavigationContext(i.AccountId)),
        InsightAction.Account when i.AccountId is { } id && i.Date is { } d =>
            navigator.NavigateToAsync(PageKey.Transactions, new NavigationContext(id, new FocusDate(d))),
        _ => Task.CompletedTask,
    };

    private static Tone ChangeTone(long current, long previous, bool moreIsGood)
    {
        if (previous == 0 || current == previous) return Tone.Neutral;
        return current > previous == moreIsGood ? Tone.Positive : Tone.Negative;
    }

    private static string ChangeText(long current, long previous)
    {
        if (previous == 0) return current == 0 ? string.Empty : "new";
        var change = (double)(current - previous) / previous;
        return Math.Abs(change) < 0.005 ? "no change" : $"{(change > 0 ? "▲" : "▼")} {Math.Abs(change):P0}";
    }

    private static string AccountsText(IReadOnlyList<AccountOverview> accounts) => accounts.Count switch
    {
        0 => "No accounts",
        1 => accounts[0].Name,
        var n => $"{n} accounts",
    };

    private static void Reset<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }
}
