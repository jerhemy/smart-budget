using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application.Dashboard;
using SmartBudget.Application.Reports;
using SmartBudget.Application.Services;
using SmartBudget.Desktop.Controls;
using SmartBudget.Desktop.Services;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>Income and spending over several months: totals, trends, where the money went and where it came from.</summary>
public sealed partial class ReportsViewModel(ReportService reports, IDialogService dialogs, INavigator navigator) : PageViewModel
{
    private static readonly string[] ChartSlots =
        ["Chart1Brush", "Chart2Brush", "Chart3Brush", "Chart4Brush", "Chart5Brush", "Chart6Brush"];

    private ReportSnapshot? _snapshot;

    public override string Title => "Reports";

    // ---- Period ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLast3), nameof(IsLast6), nameof(IsLast12), nameof(IsYearToDate), nameof(IsLastYear))]
    private ReportRange _range = ReportRange.Last6Months;

    public bool IsLast3 => Range == ReportRange.Last3Months;
    public bool IsLast6 => Range == ReportRange.Last6Months;
    public bool IsLast12 => Range == ReportRange.Last12Months;
    public bool IsYearToDate => Range == ReportRange.YearToDate;
    public bool IsLastYear => Range == ReportRange.LastYear;

    [ObservableProperty] private string _periodText = string.Empty;
    [ObservableProperty] private string _periodNote = string.Empty;
    [ObservableProperty] private bool _hasData;
    [ObservableProperty] private bool _isEmpty;

    // ---- Headline tiles ----
    [ObservableProperty] private string _incomeText = string.Empty;
    [ObservableProperty] private string _spendingText = string.Empty;
    [ObservableProperty] private string _netText = string.Empty;
    [ObservableProperty] private string _savingsRateText = string.Empty;
    [ObservableProperty] private string _averageSpendingText = string.Empty;
    [ObservableProperty] private Tone _netTone;

    [ObservableProperty] private string _incomeDelta = string.Empty;
    [ObservableProperty] private string _spendingDelta = string.Empty;
    [ObservableProperty] private string _netDelta = string.Empty;
    [ObservableProperty] private string _savingsRateDelta = string.Empty;
    [ObservableProperty] private Tone _incomeDeltaTone;
    [ObservableProperty] private Tone _spendingDeltaTone;
    [ObservableProperty] private Tone _netDeltaTone;
    [ObservableProperty] private Tone _savingsRateDeltaTone;
    [ObservableProperty] private string _compareCaption = string.Empty;
    [ObservableProperty] private string _averageCaption = string.Empty;
    [ObservableProperty] private IReadOnlyList<double> _spendingTrend = [];
    [ObservableProperty] private IReadOnlyList<double> _incomeTrend = [];

    // ---- By month ----
    [ObservableProperty] private IReadOnlyList<CashFlowPoint> _cashFlow = [];
    public ObservableCollection<ReportMonthRow> MonthRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMonthChart))]
    private bool _showMonthTable;

    public bool ShowMonthChart => !ShowMonthTable;

    // ---- Where it went / where it came from ----
    [ObservableProperty] private IReadOnlyList<DonutSegment> _groupSegments = [];
    public ObservableCollection<ReportLegendRow> GroupLegend { get; } = [];
    public ObservableCollection<ReportCategoryRow> Categories { get; } = [];
    public ObservableCollection<ReportAmountRow> IncomeSources { get; } = [];
    public ObservableCollection<ReportAmountRow> Merchants { get; } = [];
    public ObservableCollection<ReportExpenseRow> LargestExpenses { get; } = [];

    [ObservableProperty] private bool _hasSpending;
    [ObservableProperty] private bool _hasIncome;
    [ObservableProperty] private string _trendHeader = "TREND";
    [ObservableProperty] private string _changeHeader = string.Empty;
    [ObservableProperty] private string _footerNote = string.Empty;
    [ObservableProperty] private string _exportMessage = string.Empty;

    public override Task OnNavigatedToAsync(NavigationContext context) => LoadAsync();

    [RelayCommand]
    private Task SetRangeAsync(string range)
    {
        Range = Enum.Parse<ReportRange>(range);
        return LoadAsync();
    }

    [RelayCommand]
    private void SetShowMonthTable(string show) => ShowMonthTable = bool.Parse(show);

    [RelayCommand]
    private Task OpenImportAsync() => navigator.NavigateToAsync(PageKey.Import, new NavigationContext());

    [RelayCommand]
    private Task OpenCategoriesAsync() => navigator.NavigateToAsync(PageKey.Categories, new NavigationContext());

    private async Task LoadAsync()
    {
        try
        {
            ExportMessage = string.Empty;
            _snapshot = await reports.GetAsync(Range, DateOnly.FromDateTime(DateTime.Today), CancellationToken.None);
            Build(_snapshot);
        }
        catch (Exception ex)
        {
            AppLog.Error("Reports", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error loading reports", ex.Message);
        }
    }

    private void Build(ReportSnapshot r)
    {
        var c = CultureInfo.CurrentCulture;
        var p = r.Period;
        string Money(long cents, string format = "C0") => (cents / 100m).ToString(format, c);

        HasData = r.HasData;
        IsEmpty = !r.HasData;
        PeriodText = MonthSpan(p.Start, p.End, c);
        PeriodNote = r.IsLastMonthInProgress
            ? $"{p.End.ToString("MMMM", c)} is still in progress: statements run through {r.AsOf!.Value.ToString("MMMM d", c)}, so its totals will grow."
            : string.Empty;

        // ---- Tiles ----
        IncomeText = Money(r.Current.IncomeCents);
        SpendingText = Money(r.Current.SpendingCents);
        NetText = Money(r.Current.NetCents);
        NetTone = r.Current.NetCents > 0 ? Tone.Positive : r.Current.NetCents < 0 ? Tone.Negative : Tone.Neutral;
        SavingsRateText = r.Current.SavingsRate is { } rate ? rate.ToString("P0", c) : "—";
        AverageSpendingText = Money(r.AverageMonthlySpendingCents);
        AverageCaption = r.MonthsWithData == 1 ? "1 month with data" : $"Across {r.MonthsWithData} months with data";

        if (r.CanCompare)
        {
            CompareCaption = $"vs {MonthSpan(p.PreviousStart, p.PreviousEnd, c)}";
            (IncomeDelta, IncomeDeltaTone) = Change(r.Current.IncomeCents, r.Previous.IncomeCents, moreIsGood: true);
            (SpendingDelta, SpendingDeltaTone) = Change(r.Current.SpendingCents, r.Previous.SpendingCents, moreIsGood: false);

            var netChange = r.Current.NetCents - r.Previous.NetCents;
            NetDelta = netChange == 0 ? "no change" : $"{(netChange > 0 ? "▲" : "▼")} {Money(Math.Abs(netChange))}";
            NetDeltaTone = netChange > 0 ? Tone.Positive : netChange < 0 ? Tone.Negative : Tone.Neutral;

            if (r.Current.SavingsRate is { } now && r.Previous.SavingsRate is { } before)
            {
                var points = Math.Round((now - before) * 100);
                SavingsRateDelta = points == 0 ? "no change" : $"{(points > 0 ? "▲" : "▼")} {Math.Abs(points):0} pts";
                SavingsRateDeltaTone = points > 0 ? Tone.Positive : points < 0 ? Tone.Negative : Tone.Neutral;
            }
            else
            {
                (SavingsRateDelta, SavingsRateDeltaTone) = (string.Empty, Tone.Neutral);
            }
        }
        else
        {
            CompareCaption = r.HasData ? "No earlier period" : string.Empty;
            (IncomeDelta, SpendingDelta, NetDelta, SavingsRateDelta) = (string.Empty, string.Empty, string.Empty, string.Empty);
            (IncomeDeltaTone, SpendingDeltaTone, NetDeltaTone, SavingsRateDeltaTone) = (Tone.Neutral, Tone.Neutral, Tone.Neutral, Tone.Neutral);
        }

        IncomeTrend = r.Months.Select(m => m.IncomeCents / 100.0).ToArray();
        SpendingTrend = r.Months.Select(m => m.SpendingCents / 100.0).ToArray();

        // ---- By month ----
        CashFlow = r.Months
            .Select(m => new CashFlowPoint(
                m.Month.Month == 1 ? m.Month.ToString("MMM yy", c) : m.Month.ToString("MMM", c),
                m.Month.ToString("MMMM yyyy", c),
                m.IncomeCents / 100m, m.SpendingCents / 100m))
            .ToArray();
        Reset(MonthRows, r.Months.Reverse().Select(m => new ReportMonthRow(m, c)));

        // ---- Spending by group: the six biggest keep a colour, the rest fold into "Other" ----
        var spendingTotal = r.Groups.Sum(g => g.TotalCents);
        HasSpending = spendingTotal > 0;
        var top = r.Groups.Take(ChartSlots.Length).ToArray();
        var legend = top.Select((g, i) => new ReportLegendRow(g.Name, ChartSlots[i], Money(g.TotalCents), Share(g.TotalCents, spendingTotal, c))).ToList();
        var segments = top.Select((g, i) => new DonutSegment(g.Name, g.TotalCents / 100.0, ChartSlots[i], Money(g.TotalCents, "C"))).ToList();
        var other = spendingTotal - top.Sum(g => g.TotalCents);
        if (other > 0)
        {
            var count = r.Groups.Count - top.Length;
            var name = count == 1 ? r.Groups[^1].Name : $"{count} other groups";
            legend.Add(new ReportLegendRow(name, "ChartOtherBrush", Money(other), Share(other, spendingTotal, c)));
            segments.Add(new DonutSegment(name, other / 100.0, "ChartOtherBrush", Money(other, "C")));
        }
        GroupSegments = segments;
        Reset(GroupLegend, legend);

        // ---- Categories ----
        ChangeHeader = r.CanCompare ? "VS BEFORE" : string.Empty;
        TrendHeader = p.Months == 1 ? "TREND" : $"{p.Months}-MONTH TREND";
        var maxCategory = r.Categories.Select(x => x.TotalCents).DefaultIfEmpty(0).Max();
        Reset(Categories, r.Categories.Select(x => new ReportCategoryRow(x, maxCategory, spendingTotal, r.MonthsWithData, r.CanCompare, c)));

        // ---- Income, merchants, largest expenses ----
        HasIncome = r.IncomeSources.Count > 0;
        var incomeTotal = r.IncomeSources.Sum(s => s.TotalCents);
        Reset(IncomeSources, r.IncomeSources.Select(s => new ReportAmountRow(
            s.Name,
            $"{s.CategoryName}  •  {Count(s.Count, "deposit")}",
            Money(s.TotalCents, "C"),
            r.CanCompare ? ChangeText(s.TotalCents, s.PreviousCents) : Share(s.TotalCents, incomeTotal, c))));

        Reset(Merchants, r.Merchants.Select(m => new ReportAmountRow(
            m.Name,
            $"{Count(m.Count, "transaction")}  •  {Money(m.SpendingCents / Math.Max(1, m.Count), "C")} each on average",
            Money(m.SpendingCents, "C"),
            r.CanCompare ? ChangeText(m.SpendingCents, m.PreviousSpendingCents) : Share(m.SpendingCents, spendingTotal, c))));

        Reset(LargestExpenses, r.LargestExpenses.Select(t => new ReportExpenseRow(t, c)));

        var notes = new List<string>();
        if (r.TransfersExcluded > 0)
            notes.Add($"{Count(r.TransfersExcluded, "transfer")} between your own accounts {(r.TransfersExcluded == 1 ? "is" : "are")} left out of income and spending.");
        notes.Add("Refunds reduce the spending of their category.");
        FooterNote = string.Join("  ", notes);
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (_snapshot is not { HasData: true } r) return;
        try
        {
            var name = $"SmartBudget {r.Period.Start:yyyy-MM} to {r.Period.End:yyyy-MM}.csv";
            var path = await dialogs.SaveFileAsync("Export transactions", name, "CSV file", ["*.csv"]);
            if (path is null) return;

            // With a byte-order mark, so Excel reads accented merchant names correctly.
            await File.WriteAllTextAsync(path, ReportCsv.Write(r.Transactions), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            ExportMessage = $"Exported {Count(r.Transactions.Count, "transaction")} to {Path.GetFileName(path)}.";
        }
        catch (Exception ex)
        {
            AppLog.Error("Reports", "Export failed", ex);
            await dialogs.ShowErrorAsync("Couldn't export", ex.Message);
        }
    }

    // ---- Formatting helpers ----
    internal static string MonthSpan(DateOnly start, DateOnly end, CultureInfo c)
    {
        if (start.Year == end.Year && start.Month == end.Month) return start.ToString("MMMM yyyy", c);
        return start.Year == end.Year
            ? $"{start.ToString("MMM", c)} – {end.ToString("MMM yyyy", c)}"
            : $"{start.ToString("MMM yyyy", c)} – {end.ToString("MMM yyyy", c)}";
    }

    internal static string Share(long part, long total, CultureInfo c) =>
        total <= 0 ? string.Empty : ((double)part / total).ToString("P0", c);

    internal static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

    internal static string ChangeText(long current, long previous)
    {
        if (previous <= 0) return current == 0 ? string.Empty : "new";
        var change = (double)(current - previous) / previous;
        return Math.Abs(change) < 0.005 ? "no change" : $"{(change > 0 ? "▲" : "▼")} {Math.Abs(change):P0}";
    }

    private static (string Text, Tone Tone) Change(long current, long previous, bool moreIsGood)
    {
        var text = ChangeText(current, previous);
        var tone = previous <= 0 || current == previous || text == "no change"
            ? Tone.Neutral
            : current > previous == moreIsGood ? Tone.Positive : Tone.Negative;
        return (text, tone);
    }

    private static void Reset<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }
}

public sealed class ReportMonthRow(MonthCashFlow m, CultureInfo c)
{
    public string Month => m.Month.ToString("MMMM yyyy", c);
    public decimal Income => m.IncomeCents / 100m;
    public decimal Spending => m.SpendingCents / 100m;
    public decimal Net => m.NetCents / 100m;
    public bool IsNetPositive => m.NetCents > 0;
    public bool IsNetNegative => m.NetCents < 0;
    public string SavingsRate => m.IncomeCents > 0 ? ((double)m.NetCents / m.IncomeCents).ToString("P0", c) : "—";
}

/// <param name="BrushKey">Chart token shared by the legend key and the donut slice.</param>
public sealed record ReportLegendRow(string Name, string BrushKey, string AmountText, string ShareText);

/// <summary>A name with a caption on the left; an amount with a small note under it on the right.</summary>
public sealed record ReportAmountRow(string Name, string Caption, string AmountText, string NoteText);

public sealed class ReportCategoryRow(CategoryReportRow row, long maxCents, long totalCents, int monthsWithData, bool canCompare, CultureInfo c)
{
    public string Name => row.Name;
    public string GroupName => string.IsNullOrEmpty(row.GroupName) ? "Needs a category" : row.GroupName;
    public bool IsUncategorized => row.CategoryId is null;
    public string TotalText => (row.TotalCents / 100m).ToString("C", c);
    public string AverageText => (row.TotalCents / 100m / Math.Max(1, monthsWithData)).ToString("C0", c);
    public string ShareText => ReportsViewModel.Share(row.TotalCents, totalCents, c);

    /// <summary>0–100, relative to the biggest category.</summary>
    public double Share => maxCents <= 0 ? 0 : 100.0 * row.TotalCents / maxCents;

    public string ChangeText => canCompare ? ReportsViewModel.ChangeText(row.TotalCents, row.PreviousCents) : string.Empty;
    public IReadOnlyList<double> Trend { get; } = row.MonthlyCents.Select(v => v / 100.0).ToArray();
    public string TrendTip => $"{ReportsViewModel.Count(row.Count, "transaction")}, by month";
}

public sealed class ReportExpenseRow(LedgerTxn t, CultureInfo c)
{
    public string DateText => t.Date.ToString("MMM d, yyyy", c);
    public string Description => t.Description;
    public string Detail => $"{t.Category?.Name ?? "Uncategorized"}  •  {t.AccountName}";
    public string AmountText => (t.SpendingCents / 100m).ToString("C", c);
}
