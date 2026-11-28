using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application.Budgets;
using SmartBudget.Application.Services;
using SmartBudget.Desktop.Controls;
using SmartBudget.Desktop.Services;
using SmartBudget.Domain.Categories;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>Monthly budgets per category: progress for a month, plus an editor for the standing amounts.</summary>
public sealed partial class BudgetsViewModel(
    BudgetService budgets,
    CategoryService categories,
    IDialogService dialogs) : PageViewModel
{
    private static readonly CultureInfo C = CultureInfo.CurrentCulture;

    public override string Title => "Budgets";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MonthTitle))]
    private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public string MonthTitle => Month.ToString("MMMM yyyy", C);

    // ---- Summary ----
    [ObservableProperty] private decimal _totalBudget;
    [ObservableProperty] private decimal _totalSpent;
    [ObservableProperty] private string _remainingText = string.Empty;
    [ObservableProperty] private bool _isTotalOver;
    [ObservableProperty] private double _totalFraction;
    [ObservableProperty] private double _totalPace = -1;
    [ObservableProperty] private MeterTone _totalTone;
    [ObservableProperty] private string _paceNote = string.Empty;
    [ObservableProperty] private string _incomeNote = string.Empty;
    [ObservableProperty] private string _unbudgetedNote = string.Empty;

    // ---- View mode ----
    public ObservableCollection<BudgetRowViewModel> Rows { get; } = [];
    public ObservableCollection<UnbudgetedRowViewModel> Unbudgeted { get; } = [];
    public bool HasBudgets => Rows.Count > 0;
    public bool HasUnbudgeted => Unbudgeted.Count > 0;

    // ---- Edit mode ----
    public ObservableCollection<BudgetEditRowViewModel> EditRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewing))]
    private bool _isEditing;

    public bool IsViewing => !IsEditing;
    [ObservableProperty] private string _editMessage = string.Empty;

    private IReadOnlyList<Category> _categories = [];
    private IReadOnlyDictionary<long, long> _current = new Dictionary<long, long>();
    private BudgetMonth? _data;

    public override async Task OnNavigatedToAsync(NavigationContext context)
    {
        var latest = await categories.GetLatestStatementDateAsync(CancellationToken.None) ?? DateOnly.FromDateTime(DateTime.Today);
        IsEditing = false;
        await LoadAsync(new DateOnly(latest.Year, latest.Month, 1));
        if (context.Payload is "setup" && !HasBudgets)
            await SuggestAsync();
    }

    [RelayCommand] private Task PreviousMonthAsync() => LoadAsync(Month.AddMonths(-1));
    [RelayCommand] private Task NextMonthAsync() => LoadAsync(Month.AddMonths(1));

    private async Task LoadAsync(DateOnly month)
    {
        try
        {
            Month = month;
            _categories = await categories.GetCategoriesAsync(CancellationToken.None);
            _current = await budgets.GetBudgetsAsync(CancellationToken.None);
            _data = await budgets.GetMonthAsync(month, CancellationToken.None);
            BuildView(_data);
        }
        catch (Exception ex)
        {
            AppLog.Error("Budgets", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error loading budgets", ex.Message);
        }
    }

    private void BuildView(BudgetMonth d)
    {
        string Money(long cents) => (cents / 100m).ToString("C0", C);

        TotalBudget = d.TotalBudgetCents / 100m;
        TotalSpent = d.TotalSpentBudgetedCents / 100m;
        var remaining = d.TotalBudgetCents - d.TotalSpentBudgetedCents;
        IsTotalOver = remaining < 0;
        RemainingText = remaining >= 0 ? $"{Money(remaining)} left" : $"Over by {Money(-remaining)}";
        TotalFraction = d.TotalBudgetCents > 0 ? (double)d.TotalSpentBudgetedCents / d.TotalBudgetCents : 0;
        TotalPace = d.IsInProgress ? d.Elapsed : -1;
        TotalTone = IsTotalOver ? MeterTone.Over : TotalFraction >= 0.9 || (d.IsInProgress && TotalFraction > d.Elapsed + 0.1) ? MeterTone.Warning : MeterTone.Normal;

        PaceNote = d.IsInProgress
            ? $"Through {d.AsOf:MMM d} ({d.Elapsed:P0} of the month). The black tick marks an even pace."
            : $"Complete month ({d.Month:MMM 1}–{d.Month.AddMonths(1).AddDays(-1):MMM d}).";

        IncomeNote = d.AverageIncomeCents > 0
            ? $"Average income {Money(d.AverageIncomeCents)}/mo (last 3 months).  Budgeted {Money(d.TotalBudgetCents)}, " +
              (d.AverageIncomeCents >= d.TotalBudgetCents
                  ? $"leaving {Money(d.AverageIncomeCents - d.TotalBudgetCents)} unbudgeted."
                  : $"which is {Money(d.TotalBudgetCents - d.AverageIncomeCents)} more than you earn.")
            : string.Empty;

        UnbudgetedNote = d.UnbudgetedSpentCents > 0
            ? $"{Money(d.UnbudgetedSpentCents)} spent in categories without a budget this month."
            : string.Empty;

        Rows.Clear();
        string? lastGroup = null;
        foreach (var line in d.Budgeted)
        {
            Rows.Add(new BudgetRowViewModel(line, d, line.Category.GroupName != lastGroup));
            lastGroup = line.Category.GroupName;
        }

        Unbudgeted.Clear();
        foreach (var line in d.Unbudgeted)
            Unbudgeted.Add(new UnbudgetedRowViewModel(line, AddBudgetAsync));

        OnPropertyChanged(nameof(HasBudgets));
        OnPropertyChanged(nameof(HasUnbudgeted));
    }

    private async Task AddBudgetAsync(long categoryId, long? cents)
    {
        if (cents is null)
        {
            Edit();
            EditMessage = $"Set a monthly amount for {_categories.FirstOrDefault(c => c.Id == categoryId)?.Name}. " +
                          "For a once-a-year bill, a twelfth of it per month spreads the cost.";
            return;
        }
        await budgets.SetAsync(new Dictionary<long, long?> { [categoryId] = cents }, CancellationToken.None);
        await LoadAsync(Month);
    }

    // ---- Editing ----

    [RelayCommand]
    private void Edit()
    {
        var averages = (_data?.Budgeted ?? []).Concat(_data?.Unbudgeted ?? []).ToDictionary(b => b.Category.Id, b => b.AverageCents);
        EditRows.Clear();
        string? lastGroup = null;
        foreach (var c in _categories.Where(c => c.Kind == CategoryKind.Expense))
        {
            EditRows.Add(new BudgetEditRowViewModel(c, _current.TryGetValue(c.Id, out var b) ? b : null,
                averages.GetValueOrDefault(c.Id), c.GroupName != lastGroup));
            lastGroup = c.GroupName;
        }
        EditMessage = "Leave a box empty for no budget. Amounts are per month.";
        IsEditing = true;
    }

    /// <summary>Fill every empty budget with the 3-month average, rounded up to $10.</summary>
    [RelayCommand]
    private async Task SuggestAsync()
    {
        if (!IsEditing) Edit();
        var suggestions = await budgets.SuggestAsync(Month, CancellationToken.None);
        var filled = 0;
        foreach (var row in EditRows.Where(r => string.IsNullOrWhiteSpace(r.AmountText)))
        {
            if (!suggestions.TryGetValue(row.CategoryId, out var cents)) continue;
            row.AmountText = (cents / 100m).ToString("0", C);
            filled++;
        }
        EditMessage = filled == 0
            ? "No suggestions: there was no spending in empty categories during the previous 3 months."
            : $"Filled {filled} budgets from your average spending in {Month.AddMonths(-3):MMM}–{Month.AddMonths(-1):MMM yyyy}. Review and Save.";
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var changes = new Dictionary<long, long?>();
        foreach (var row in EditRows)
        {
            var text = row.AmountText.Trim();
            long? cents = null;
            if (text.Length > 0)
            {
                if (!decimal.TryParse(text, NumberStyles.Currency, C, out var amount) || amount < 0)
                {
                    EditMessage = $"\"{text}\" for {row.Name} isn't a valid amount.";
                    return;
                }
                cents = (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
            }

            var existing = _current.TryGetValue(row.CategoryId, out var e) ? e : (long?)null;
            if (existing != cents) changes[row.CategoryId] = cents;
        }

        if (changes.Count > 0)
            await budgets.SetAsync(changes, CancellationToken.None);

        IsEditing = false;
        await LoadAsync(Month);
    }

    [RelayCommand]
    private void Cancel() => IsEditing = false;
}

public sealed class BudgetRowViewModel(BudgetLine line, BudgetMonth month, bool isGroupStart)
{
    private static string Money(long cents) => (cents / 100m).ToString("C0", CultureInfo.CurrentCulture);

    public string Name => line.Category.Name;
    public string GroupName => line.Category.GroupName;
    public bool IsGroupStart => isGroupStart;

    public string AmountText => $"{Money(line.SpentCents)} of {Money(line.BudgetCents ?? 0)}";
    public double Fraction => line.UsedFraction;
    public double Pace => month.IsInProgress ? month.Elapsed : -1;

    public MeterTone Tone => line.Status switch
    {
        BudgetStatus.OverBudget => MeterTone.Over,
        BudgetStatus.NearLimit or BudgetStatus.OnPaceToExceed => MeterTone.Warning,
        _ => MeterTone.Normal,
    };

    public bool IsOver => line.Status == BudgetStatus.OverBudget;
    public bool IsWarning => line.Status is BudgetStatus.NearLimit or BudgetStatus.OnPaceToExceed;

    /// <summary>Status always shown as words (plus a glyph), never colour alone.</summary>
    public string StatusText => line.Status switch
    {
        BudgetStatus.OverBudget => $"⚠ Over by {Money(-line.RemainingCents)}",
        BudgetStatus.NearLimit => $"⚠ {Money(line.RemainingCents)} left",
        BudgetStatus.OnPaceToExceed => $"⚠ On pace for {Money(line.ProjectedCents ?? 0)}",
        _ when line.RemainingCents == 0 => "Right on budget",
        _ => $"{Money(line.RemainingCents)} left",
    };

    public string AverageText => line.AverageCents > 0 ? $"3-mo avg {Money(line.AverageCents)}" : "no spending in the previous 3 months";
}

public sealed class UnbudgetedRowViewModel(BudgetLine line, Func<long, long?, Task> onAdd)
{
    private static string Money(long cents) => (cents / 100m).ToString("C0", CultureInfo.CurrentCulture);

    public long CategoryId => line.Category.Id;
    public string Name => line.Category.Name;
    public string GroupName => line.Category.GroupName;
    public string SpentText => $"{Money(line.SpentCents)} this month";
    public string AverageText => line.AverageCents > 0 ? $"avg {Money(line.AverageCents)}/mo" : "new";

    /// <summary>
    /// 3-month average rounded up to $10. With no history (a one-off like an annual premium) this month's amount
    /// would be a poor monthly budget, so the user is sent to the editor instead.
    /// </summary>
    public long? SuggestedCents => line.AverageCents > 0 ? BudgetCalculator.RoundUpToTenDollars(line.AverageCents) : null;
    public string AddText => SuggestedCents is { } s ? $"Budget {Money(s)}" : "Set budget…";

    public IAsyncRelayCommand AddCommand { get; } = new AsyncRelayCommand(() => onAdd(line.Category.Id,
        line.AverageCents > 0 ? BudgetCalculator.RoundUpToTenDollars(line.AverageCents) : null));
}

public sealed partial class BudgetEditRowViewModel : ViewModelBase
{
    public BudgetEditRowViewModel(Category category, long? budgetCents, long averageCents, bool isGroupStart)
    {
        CategoryId = category.Id;
        Name = category.Name;
        GroupName = category.GroupName;
        IsGroupStart = isGroupStart;
        _amountText = budgetCents is { } b ? (b / 100m).ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
        Hint = averageCents > 0 ? $"avg {(averageCents / 100m).ToString("C0", CultureInfo.CurrentCulture)}/mo" : string.Empty;
    }

    public long CategoryId { get; }
    public string Name { get; }
    public string GroupName { get; }
    public bool IsGroupStart { get; }
    public string Hint { get; }

    [ObservableProperty] private string _amountText;
}
