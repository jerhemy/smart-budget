using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application.Dashboard;

namespace SmartBudget.Desktop.ViewModels;

public sealed class InsightItemViewModel(Insight insight, Func<Insight, Task> onAction)
{
    public string Title => insight.Title;
    public string Detail => insight.Detail;

    // Status colour always ships with an icon glyph and a word, never colour alone.
    public string Glyph => insight.Severity switch
    {
        InsightSeverity.Critical => "!",
        InsightSeverity.Warning => "!",
        InsightSeverity.Good => "✓",
        _ => "i",
    };

    public string SeverityText => insight.Severity switch
    {
        InsightSeverity.Critical => "Alert",
        InsightSeverity.Warning => "Warning",
        InsightSeverity.Good => "Good",
        _ => "Info",
    };

    public bool IsCritical => insight.Severity == InsightSeverity.Critical;
    public bool IsWarning => insight.Severity == InsightSeverity.Warning;
    public bool IsGood => insight.Severity == InsightSeverity.Good;
    public bool IsInfo => insight.Severity == InsightSeverity.Info;

    public string? ActionText => insight.Action switch
    {
        InsightAction.Import => "Import statement",
        InsightAction.Recurring => "Review recurring",
        InsightAction.Account => "View transaction",
        InsightAction.Categories => "Categorize",
        InsightAction.Budgets => "View budgets",
        _ => null,
    };

    public bool HasAction => ActionText is not null;
    public IAsyncRelayCommand ActionCommand { get; } = new AsyncRelayCommand(() => onAction(insight));
}

public sealed class UpcomingItemViewModel(UpcomingItem item)
{
    public string DateText => item.Date.ToString("ddd, MMM d", CultureInfo.CurrentCulture);
    public string DayText => item.Date.Day.ToString(CultureInfo.CurrentCulture);
    public string MonthText => item.Date.ToString("MMM", CultureInfo.CurrentCulture).ToUpper(CultureInfo.CurrentCulture);
    public string WeekdayText => item.Date.ToString("dddd", CultureInfo.CurrentCulture);
    public string Name => item.Name;
    public string AccountName => item.AccountName;
    public decimal Amount => item.AmountCents / 100m;
    public bool IsPositive => Amount > 0;
    public bool IsNegative => Amount < 0;
}

/// <summary>A row in the dashboard's top-spending list (a category or a merchant).</summary>
public sealed class SpendItemViewModel(string name, string? subtitle, long spendingCents, long previousCents, int count, long maxCents, string previousLabel)
{
    public static SpendItemViewModel From(MerchantSpend m, long max, string prev) =>
        new(m.Name, null, m.SpendingCents, m.PreviousSpendingCents, m.Count, max, prev);

    public static SpendItemViewModel From(CategorySpend c, long max, string prev, string brushKey) =>
        new(c.Name, string.IsNullOrEmpty(c.GroupName) ? null : c.GroupName, c.SpendingCents, c.PreviousSpendingCents, c.Count, max, prev)
        {
            BrushKey = brushKey,
        };

    /// <summary>Chart token for this row's legend key and donut slice.</summary>
    public string BrushKey { get; init; } = "Chart1Brush";

    public string Name => name;
    public string? Subtitle => subtitle;
    public bool IsUncategorized => subtitle is null && name == "Uncategorized";
    public decimal Amount => spendingCents / 100m;
    public string CountText => (count == 1 ? "1 transaction" : $"{count} transactions") + (subtitle is null ? "" : $"  •  {subtitle}");

    /// <summary>0–100, relative to the biggest row.</summary>
    public double Share => maxCents <= 0 ? 0 : 100.0 * spendingCents / maxCents;

    public string ChangeText
    {
        get
        {
            if (previousCents <= 0) return $"new vs {previousLabel}";
            var change = (double)(spendingCents - previousCents) / previousCents;
            return Math.Abs(change) < 0.005
                ? $"same as {previousLabel}"
                : $"{(change > 0 ? "▲" : "▼")} {Math.Abs(change):P0} vs {previousLabel}";
        }
    }
}

public sealed class AccountItemViewModel(AccountOverview a, DateOnly today, Func<long, Task> onOpen)
{
    public string Name => a.Name;
    public decimal Balance => a.BalanceCents / 100m;
    public bool IsPositive => Balance > 0;
    public bool IsNegative => Balance < 0;
    public IReadOnlyList<double> Sparkline { get; } = a.BalanceHistoryCents.Select(c => c / 100.0).ToArray();

    public bool IsStale => a.StatementsThrough is { } s && s < today.AddDays(-DashboardService.StaleAfterDays);
    public string StatementsText => a.StatementsThrough is { } s ? $"Statements through {s:MMM d, yyyy}" : "No transactions yet";

    public string ChangeText
    {
        get
        {
            var change = a.Change30Cents / 100m;
            var to = a.StatementsThrough is { } s ? $" to {s:MMM d}" : "";
            return change == 0
                ? $"No change in 30 days{to}"
                : $"{(change > 0 ? "▲" : "▼")} {Math.Abs(change).ToString("C", CultureInfo.CurrentCulture)} in 30 days{to}";
        }
    }

    public IAsyncRelayCommand OpenCommand { get; } = new AsyncRelayCommand(() => onOpen(a.Id));
}

public sealed class RecentItemViewModel(LedgerTxn t, Func<LedgerTxn, Task> onOpen)
{
    public string DateText => t.Date.ToString("MMM d", CultureInfo.CurrentCulture);
    public string Description => t.Description;
    public string AccountName => t.AccountName;
    public bool IsTransfer => t.IsTransfer;
    public decimal Amount => t.AmountCents / 100m;
    public bool IsPositive => Amount > 0;
    public bool IsNegative => Amount < 0;
    public IAsyncRelayCommand OpenCommand { get; } = new AsyncRelayCommand(() => onOpen(t));
}

public sealed class CashFlowRowViewModel(MonthCashFlow m)
{
    public string Month => m.Month.ToString("MMM yyyy", CultureInfo.CurrentCulture);
    public decimal Income => m.IncomeCents / 100m;
    public decimal Spending => m.SpendingCents / 100m;
    public decimal Net => m.NetCents / 100m;
    public bool IsNetPositive => Net > 0;
    public bool IsNetNegative => Net < 0;
}

/// <summary>One account's balance chart: the past 12 months, or the next 12 as forecast.</summary>
public sealed partial class BalanceTrendItemViewModel : ViewModelBase
{
    private readonly AccountBalanceTrend _trend;

    public BalanceTrendItemViewModel(AccountBalanceTrend trend, bool forecast, Func<long, Task> onOpen)
    {
        _trend = trend;
        OpenCommand = new AsyncRelayCommand(() => onOpen(trend.AccountId));
        Show(forecast);
    }

    public string Name => _trend.AccountName;
    public IAsyncRelayCommand OpenCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChart))]
    private IReadOnlyList<Controls.BalanceChartPoint> _points = [];

    /// <summary>Balance at the end of the range: today's, or where the forecast lands.</summary>
    [ObservableProperty] private string _valueLabel = string.Empty;
    [ObservableProperty] private decimal _value;
    [ObservableProperty] private bool _isValueNegative;

    /// <summary>The answer to "does it go under zero, and when".</summary>
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private Controls.Tone _statusTone;
    [ObservableProperty] private string _detail = string.Empty;

    public bool HasChart => Points.Count >= 2;

    public void Show(bool forecast)
    {
        var c = CultureInfo.CurrentCulture;
        var points = forecast ? _trend.Forecast : _trend.History;
        Points = points.Select(p => new Controls.BalanceChartPoint(p.Date, p.BalanceCents / 100m, p.IsProjected)).ToArray();
        if (points.Count == 0) return;

        var first = points[0];
        var last = points[^1];
        var low = points.MinBy(p => p.BalanceCents)!;
        var firstNegative = points.FirstOrDefault(p => p.BalanceCents < 0);
        static string Day(DateOnly d) => d.ToString("MMM d, yyyy", CultureInfo.CurrentCulture);

        Value = last.BalanceCents / 100m;
        IsValueNegative = last.BalanceCents < 0;
        ValueLabel = !forecast ? "Balance today" : last.Date == _trend.Today ? "Balance today" : $"Projected {Day(last.Date)}";

        if (firstNegative is null)
        {
            Status = forecast ? "Stays above $0" : "Stayed above $0";
            StatusTone = Controls.Tone.Positive;
        }
        else
        {
            Status = firstNegative.Date == first.Date
                ? (forecast ? "Below $0 today" : $"Below $0 on {Day(first.Date)}")
                : $"{(forecast ? "Goes" : "Went")} below $0 on {Day(firstNegative.Date)}";
            StatusTone = Controls.Tone.Negative;
        }

        var change = last.BalanceCents - first.BalanceCents;
        var changeText = change == 0
            ? "no change"
            : $"{(change > 0 ? "▲" : "▼")} {(Math.Abs(change) / 100m).ToString("C0", c)}";
        Detail = $"Low {(low.BalanceCents / 100m).ToString("C0", c)} on {Day(low.Date)}  •  {changeText} " +
                 (forecast ? $"by {Day(last.Date)}" : $"since {Day(first.Date)}");
        if (forecast && _trend.RecurringCount == 0)
            Detail += "  •  no recurring bills or deposits to forecast from";
    }
}
