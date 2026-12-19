using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application.Dashboard;
using SmartBudget.Application.Budgets;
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

    // ---- Spending breakdown (donut + legend) ----
    [ObservableProperty] private IReadOnlyList<DonutSegment> _spendingSegments = [];
    [ObservableProperty] private string _spendingTotalText = string.Empty;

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
    [ObservableProperty] private string _accountsSubtitle = "Balance today  •  6-month trend to last statement";
    [ObservableProperty] private bool _hasCashFlow;
    [ObservableProperty] private bool _isFirstRun;
    [ObservableProperty] private string _transfersNote = string.Empty;

    // ---- Balance per account ----
    public ObservableCollection<BalanceTrendItemViewModel> BalanceTrends { get; } = [];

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

    // ---- Panels ----
    public ObservableCollection<InsightItemViewModel> Insights { get; } = [];
    public ObservableCollection<UpcomingItemViewModel> Upcoming { get; } = [];
    public ObservableCollection<SpendItemViewModel> TopMerchants { get; } = [];
    public ObservableCollection<SpendItemViewModel> TopCategories { get; } = [];

    /// <summary>Top-spending panel shows merchants instead of categories.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCategories))]
    private bool _showMerchants;

    public bool ShowCategories => !ShowMerchants;
    public bool HasTopCategories => TopCategories.Count > 0;
    public ObservableCollection<AccountItemViewModel> Accounts { get; } = [];
    public ObservableCollection<RecentItemViewModel> Recent { get; } = [];

    [ObservableProperty] private string _upcomingSummary = string.Empty;
    [ObservableProperty] private string _upcomingMore = string.Empty;
    [ObservableProperty] private string _topSpendingSubtitle = string.Empty;

    // ---- Budgets ----
    public ObservableCollection<BudgetRowViewModel> BudgetRows { get; } = [];
    [ObservableProperty] private bool _hasBudgets;
    [ObservableProperty] private string _budgetSubtitle = string.Empty;
    [ObservableProperty] private string _budgetSummary = string.Empty;
    [ObservableProperty] private string _budgetRemaining = string.Empty;
    [ObservableProperty] private bool _isBudgetOver;
    [ObservableProperty] private double _budgetFraction;
    [ObservableProperty] private double _budgetPace = -1;
    [ObservableProperty] private MeterTone _budgetTone;

    public bool HasInsights => Insights.Count > 0;
    public bool HasUpcoming => Upcoming.Count > 0;
    public bool HasTopMerchants => TopMerchants.Count > 0;
    public bool HasRecent => Recent.Count > 0;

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
        CurrentCard.Subtitle = $"{AccountsText(s.Accounts)}  •  As of {today.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
        var delta = history[^1] - history[^2];
        CurrentCard.FooterText = delta == 0 ? "No change this month" : $"{(delta > 0 ? "▲" : "▼")} {Money(Math.Abs(delta))} since {today:MMM} 1";
        CurrentCard.IsFooterUp = delta > 0;
        CurrentCard.IsFooterDown = delta < 0;

        // With cards in the mix the headline is cash minus what is owed; show both halves.
        var cards = s.Accounts.Where(a => a.IsCreditCard).ToArray();
        var owed = -cards.Sum(a => a.BalanceCents);
        AccountsSubtitle = cards.Length == 0
            ? "Balance today  •  6-month trend to last statement"
            : "Bank accounts, then credit cards  •  6-month trend";
        BalanceBreakdown = cards.Length == 0
            ? string.Empty
            : $"Cash {Money(s.TotalBalanceCents + owed, "C0")}  •  " +
              (owed >= 0 ? $"cards owed {Money(owed, "C0")}" : $"card credit {Money(-owed, "C0")}");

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

        var maxMerchant = s.TopMerchants.Select(m => m.SpendingCents).DefaultIfEmpty(0).Max();
        Reset(TopMerchants, s.TopMerchants.Select(m => SpendItemViewModel.From(m, maxMerchant, prevLabel)));
        var topCategories = s.SpendingByCategory.Take(6).ToArray();
        var maxCategory = topCategories.Select(c => c.SpendingCents).DefaultIfEmpty(0).Max();
        Reset(TopCategories, topCategories.Select((c, i) => SpendItemViewModel.From(c, maxCategory, prevLabel, ChartSlots[i])));

        // Donut: the same six categories in the same colours, everything else folded into "Other".
        var categoryTotal = s.SpendingByCategory.Sum(x => Math.Max(0, x.SpendingCents));
        var segments = topCategories
            .Where(x => x.SpendingCents > 0)
            .Select((x, i) => new DonutSegment(x.Name, x.SpendingCents / 100.0, ChartSlots[i], Money(x.SpendingCents)))
            .ToList();
        var otherCents = categoryTotal - topCategories.Sum(x => Math.Max(0, x.SpendingCents));
        if (otherCents > 0)
            segments.Add(new DonutSegment("Other categories", otherCents / 100.0, "ChartOtherBrush", Money(otherCents)));
        SpendingSegments = segments;
        SpendingTotalText = Money(categoryTotal, "C0");

        UpcomingMarks = s.Upcoming
            .Select(u => new CalendarMark(u.Date, $"{u.Name}  {Money(u.AmountCents)}", u.AmountCents > 0))
            .ToArray();
        TopSpendingSubtitle = PeriodTitle;

        BuildBudgets(s.Budget);

        Reset(Accounts, s.Accounts.OrderBy(a => a.IsCreditCard).Select(a => new AccountItemViewModel(a, today, OpenAccountAsync)));
        Reset(Recent, s.Recent.Select(t => new RecentItemViewModel(t, OpenTransactionAsync)));
        Reset(BalanceTrends, s.BalanceTrends.Select(t => new BalanceTrendItemViewModel(t, ShowBalanceForecast, OpenAccountAsync)));
        OnPropertyChanged(nameof(HasBalanceTrends));

        OnPropertyChanged(nameof(HasInsights));
        OnPropertyChanged(nameof(HasUpcoming));
        OnPropertyChanged(nameof(HasTopMerchants));
        OnPropertyChanged(nameof(HasTopCategories));
        OnPropertyChanged(nameof(HasRecent));
    }

    [RelayCommand]
    private void ToggleCashFlowTable() => ShowCashFlowTable = !ShowCashFlowTable;

    [RelayCommand]
    private void SetShowMerchants(string value) => ShowMerchants = bool.Parse(value);

    [RelayCommand]
    private void SetShowBalanceForecast(string value) => ShowBalanceForecast = bool.Parse(value);

    [RelayCommand]
    private Task OpenRecurringAsync() => navigator.NavigateToAsync(PageKey.Recurring, new NavigationContext());

    private void BuildBudgets(BudgetMonth b)
    {
        var c = CultureInfo.CurrentCulture;
        HasBudgets = b.Budgeted.Count > 0;
        BudgetSubtitle = b.IsInProgress
            ? $"{b.Month:MMMM yyyy} through {b.AsOf:MMM d}  •  most used first"
            : $"{b.Month:MMMM yyyy}  •  most used first";
        BudgetSummary = $"{(b.TotalSpentBudgetedCents / 100m).ToString("C0", c)} spent of {(b.TotalBudgetCents / 100m).ToString("C0", c)}";
        var remaining = b.TotalBudgetCents - b.TotalSpentBudgetedCents;
        IsBudgetOver = remaining < 0;
        BudgetRemaining = remaining >= 0 ? $"{(remaining / 100m).ToString("C0", c)} left" : $"Over by {(-remaining / 100m).ToString("C0", c)}";
        BudgetFraction = b.TotalBudgetCents > 0 ? (double)b.TotalSpentBudgetedCents / b.TotalBudgetCents : 0;
        BudgetPace = b.IsInProgress ? b.Elapsed : -1;
        // Same rule as the Budgets page, so the two meters never disagree.
        BudgetTone = IsBudgetOver ? MeterTone.Over
            : BudgetFraction >= 0.9 || (b.IsInProgress && BudgetFraction > b.Elapsed + 0.1) ? MeterTone.Warning
            : MeterTone.Normal;
        Reset(BudgetRows, b.Budgeted.OrderByDescending(l => l.UsedFraction).Take(6).Select(l => new BudgetRowViewModel(l, b, false)));
    }

    [RelayCommand]
    private Task OpenBudgetsAsync() => navigator.NavigateToAsync(PageKey.Budgets, new NavigationContext());

    [RelayCommand]
    private Task SetUpBudgetsAsync() => navigator.NavigateToAsync(PageKey.Budgets, new NavigationContext(Payload: "setup"));

    [RelayCommand]
    private Task OpenCategoriesAsync() => navigator.NavigateToAsync(PageKey.Categories, new NavigationContext());

    [RelayCommand]
    private Task OpenImportAsync() => navigator.NavigateToAsync(PageKey.Import, new NavigationContext());

    private Task OpenAccountAsync(long accountId) =>
        navigator.NavigateToAsync(PageKey.Transactions, new NavigationContext(AccountId: accountId));

    private Task OpenTransactionAsync(LedgerTxn t) =>
        navigator.NavigateToAsync(PageKey.Transactions, new NavigationContext(t.AccountId, new FocusDate(t.Date, t.Id)));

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

    /// <summary>Categorical chart tokens in their fixed order; a row keeps its slot in the legend and the ring.</summary>
    private static readonly string[] ChartSlots =
        ["Chart1Brush", "Chart2Brush", "Chart3Brush", "Chart4Brush", "Chart5Brush", "Chart6Brush"];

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
