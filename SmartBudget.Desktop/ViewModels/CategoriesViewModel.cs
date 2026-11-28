using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application.Categories;
using SmartBudget.Application.Dashboard;
using SmartBudget.Application.Services;
using SmartBudget.Desktop.Services;
using SmartBudget.Domain.Categories;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>Spending by category for a month, merchant review, and merchant rules.</summary>
public sealed partial class CategoriesViewModel(CategoryService categories, IDialogService dialogs) : PageViewModel
{
    private const int ReviewMonths = 6;

    private IReadOnlyList<LedgerTxn> _ledger = [];
    private IReadOnlyList<Category> _allCategories = [];
    private DateOnly? _latest;

    public override string Title => "Categories";

    // ---- Month ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MonthTitle))]
    private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public string MonthTitle => Month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);

    [ObservableProperty] private int _selectedTab;

    // ---- Spending tab ----
    public ObservableCollection<CategoryRowViewModel> Rows { get; } = [];
    public ObservableCollection<CategoryTxnViewModel> SelectedTransactions { get; } = [];

    [ObservableProperty] private CategoryRowViewModel? _selectedRow;
    [ObservableProperty] private decimal _monthIncome;
    [ObservableProperty] private decimal _monthSpending;
    [ObservableProperty] private string _excludedText = string.Empty;
    public bool HasRows => Rows.Count > 0;
    public bool HasSelection => SelectedRow is not null;

    partial void OnSelectedRowChanged(CategoryRowViewModel? value)
    {
        SelectedTransactions.Clear();
        if (value is not null)
        {
            var monthEnd = Month.AddMonths(1);
            foreach (var t in _ledger.Where(t => t.Date >= Month && t.Date < monthEnd && value.Matches(t))
                         .OrderByDescending(t => t.Date).ThenByDescending(t => t.Id))
                SelectedTransactions.Add(new CategoryTxnViewModel(t, ChangeCategoryAsync));
        }
        OnPropertyChanged(nameof(HasSelection));
    }

    // ---- Review tab ----
    public ObservableCollection<ReviewMerchantViewModel> Review { get; } = [];
    [ObservableProperty] private string _reviewHeader = "Needs review";
    public bool HasReview => Review.Count > 0;

    // ---- Rules tab ----
    public ObservableCollection<RuleViewModel> Rules { get; } = [];
    [ObservableProperty] private string _rulesHeader = "Rules";
    public bool HasRules => Rules.Count > 0;

    // ---- New category ----
    public ObservableCollection<CategoryGroup> Groups { get; } = [];
    [ObservableProperty] private CategoryGroup? _newCategoryGroup;
    [ObservableProperty] private string _newCategoryName = string.Empty;
    [ObservableProperty] private string _newCategoryMessage = string.Empty;

    public IReadOnlyList<CategoryOption> CategoryOptions { get; private set; } = [];

    public override async Task OnNavigatedToAsync(NavigationContext context)
    {
        // Start on the latest month with statement data (statements may be older than today).
        var start = await categories.GetLatestStatementDateAsync(CancellationToken.None) ?? DateOnly.FromDateTime(DateTime.Today);
        await LoadAsync(new DateOnly(start.Year, start.Month, 1));
    }

    [RelayCommand] private Task PreviousMonthAsync() => LoadAsync(Month.AddMonths(-1));
    [RelayCommand] private Task NextMonthAsync() => LoadAsync(Month.AddMonths(1));

    private async Task LoadAsync(DateOnly month, long? reselectCategoryId = null, bool reselect = false)
    {
        try
        {
            var previous = SelectedRow;
            Month = month;

            var ledger = await categories.LoadLedgerAsync(month.AddMonths(-ReviewMonths + 1).AddMonths(-1), month.AddMonths(1), CancellationToken.None);
            _ledger = ledger.Transactions;
            _latest = ledger.LatestDate;
            _allCategories = await categories.GetCategoriesAsync(CancellationToken.None);
            CategoryOptions = CategoryOption.Build(_allCategories);
            OnPropertyChanged(nameof(CategoryOptions));

            BuildSpending();
            BuildReview();
            await BuildRulesAsync();
            await LoadGroupsAsync();

            if (reselect)
                SelectedRow = Rows.FirstOrDefault(r => r.Key == previous?.Key) ?? Rows.FirstOrDefault(r => r.CategoryId == reselectCategoryId);
        }
        catch (Exception ex)
        {
            AppLog.Error("Categories", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error loading categories", ex.Message);
        }
    }

    private void BuildSpending()
    {
        var start = Month;
        var end = Month.AddMonths(1).AddDays(-1);
        var monthTxns = _ledger.Where(t => t.Date >= start && t.Date <= end).ToArray();
        var summary = LedgerAnalytics.Summarize(monthTxns, start, end);
        MonthIncome = summary.IncomeCents / 100m;
        MonthSpending = summary.SpendingCents / 100m;

        var excluded = monthTxns.Where(t => t.IsExcluded && t.Category is not { IsInitialBalance: true }).ToArray();
        ExcludedText = excluded.Length == 0
            ? string.Empty
            : $"{excluded.Length} transfers and savings movements ({(excluded.Where(t => t.AmountCents < 0).Sum(t => -t.AmountCents) / 100m).ToString("C", CultureInfo.CurrentCulture)} out) aren't counted as spending or income.";

        var prevStart = start.AddMonths(-1);
        var spend = LedgerAnalytics.SpendingByCategory(_ledger, start, end, prevStart, start.AddDays(-1));
        var maxSpend = spend.Select(s => s.SpendingCents).DefaultIfEmpty(0).Max();
        var byId = _allCategories.ToDictionary(c => c.Id);

        var rows = new List<CategoryRowViewModel>();

        // Spending, grouped (biggest groups first); uncategorised last.
        foreach (var group in spend.Where(s => s.CategoryId is not null)
                     .GroupBy(s => s.GroupName)
                     .OrderByDescending(g => g.Sum(s => s.SpendingCents)))
        {
            var total = group.Sum(s => s.SpendingCents);
            var first = true;
            foreach (var s in group.OrderByDescending(s => s.SpendingCents))
            {
                rows.Add(new CategoryRowViewModel(s.CategoryId, s.Name, group.Key, total, first, s.SpendingCents,
                    s.PreviousSpendingCents, s.Count, maxSpend, CategoryRowKind.Spending));
                first = false;
            }
        }
        if (spend.FirstOrDefault(s => s.CategoryId is null) is { } uncategorized)
        {
            rows.Add(new CategoryRowViewModel(null, "Uncategorized", "Uncategorized spending", uncategorized.SpendingCents, true,
                uncategorized.SpendingCents, uncategorized.PreviousSpendingCents, uncategorized.Count, maxSpend, CategoryRowKind.Spending));
        }

        // Income, one group.
        var income = monthTxns.Where(t => t.IncomeCents != 0)
            .GroupBy(t => t.Category?.Id)
            .Select(g => (Id: g.Key, Name: g.First().Category?.Name ?? "Uncategorized", Cents: g.Sum(t => t.IncomeCents), Count: g.Count()))
            .Where(x => x.Cents > 0)
            .OrderByDescending(x => x.Cents)
            .ToArray();
        var incomeTotal = income.Sum(x => x.Cents);
        for (var i = 0; i < income.Length; i++)
        {
            rows.Add(new CategoryRowViewModel(income[i].Id, income[i].Name, "Income", incomeTotal, i == 0, income[i].Cents,
                null, income[i].Count, incomeTotal, CategoryRowKind.Income));
        }

        Rows.Clear();
        foreach (var r in rows) Rows.Add(r);
        OnPropertyChanged(nameof(HasRows));
        SelectedRow = null;
    }

    private void BuildReview()
    {
        var end = Month.AddMonths(1);
        var window = _ledger.Where(t => t.Date >= Month.AddMonths(-ReviewMonths + 1) && t.Date < end).ToArray();
        var merchants = CategoryService.FindUncategorized(window);

        // Choices here always become merchant rules, which an initial balance can't be.
        var options = CategoryOptions.Where(o => o.Category is not { IsInitialBalance: true }).ToArray();
        Review.Clear();
        foreach (var m in merchants.Take(100))
            Review.Add(new ReviewMerchantViewModel(m, options, ApplyMerchantRuleAsync));

        ReviewHeader = merchants.Count == 0 ? "Needs review" : $"Needs review ({merchants.Count})";
        OnPropertyChanged(nameof(HasReview));
    }

    private async Task BuildRulesAsync()
    {
        var rules = await categories.GetRulesAsync(CancellationToken.None);
        Rules.Clear();
        foreach (var r in rules)
            Rules.Add(new RuleViewModel(r, RemoveRuleAsync));
        RulesHeader = rules.Count == 0 ? "Rules" : $"Rules ({rules.Count})";
        OnPropertyChanged(nameof(HasRules));
    }

    private async Task LoadGroupsAsync()
    {
        var groups = await categories.GetGroupsAsync(CancellationToken.None);
        var keep = NewCategoryGroup?.Id;
        Groups.Clear();
        foreach (var g in groups) Groups.Add(g);
        NewCategoryGroup = Groups.FirstOrDefault(g => g.Id == keep) ?? Groups.FirstOrDefault(g => g.Code == "LIFESTYLE") ?? Groups.FirstOrDefault();
    }

    private async Task ChangeCategoryAsync(LedgerTxn t)
    {
        var vm = new CategorizeViewModel(t.Description, t.AmountCents / 100m, t.Date, _allCategories, t.Category?.Id);
        if (!await dialogs.ShowCategorizeAsync(vm)) return;
        await categories.CategorizeAsync(t.Id, t.Description, vm.Selected.Id, vm.ApplyToMerchant, CancellationToken.None);
        await LoadAsync(Month, SelectedRow?.CategoryId, reselect: true);
    }

    private async Task ApplyMerchantRuleAsync(ReviewMerchantViewModel m)
    {
        if (m.Choice?.Id is not { } id) return;
        await categories.SetMerchantRuleAsync(m.MerchantKey, id, CancellationToken.None);
        await LoadAsync(Month);
        SelectedTab = 1;
    }

    private async Task RemoveRuleAsync(string merchantKey)
    {
        await categories.SetMerchantRuleAsync(merchantKey, null, CancellationToken.None);
        await LoadAsync(Month);
        SelectedTab = 2;
    }

    [RelayCommand]
    private async Task AddCategoryAsync()
    {
        var name = NewCategoryName.Trim();
        if (NewCategoryGroup is null || name.Length == 0)
        {
            NewCategoryMessage = "Choose a group and enter a name.";
            return;
        }
        if (_allCategories.Any(c => c.GroupId == NewCategoryGroup.Id && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            NewCategoryMessage = $"{NewCategoryGroup.Name} already has \"{name}\".";
            return;
        }

        var added = await categories.AddCategoryAsync(NewCategoryGroup.Id, name, CancellationToken.None);
        NewCategoryName = string.Empty;
        await LoadAsync(Month);
        NewCategoryMessage = $"Added {added.DisplayName}.";
        SelectedTab = 2;
    }
}

public enum CategoryRowKind
{
    Spending,
    Income,
}

public sealed class CategoryRowViewModel(
    long? categoryId,
    string name,
    string groupName,
    long groupTotalCents,
    bool isGroupStart,
    long cents,
    long? previousCents,
    int count,
    long maxCents,
    CategoryRowKind kind)
{
    public long? CategoryId => categoryId;
    public string Key => $"{kind}:{categoryId}";
    public string Name => name;
    public string GroupName => groupName;
    public bool IsGroupStart => isGroupStart;
    public decimal GroupTotal => groupTotalCents / 100m;
    public decimal Amount => cents / 100m;
    public bool IsIncome => kind == CategoryRowKind.Income;
    public bool IsUncategorized => categoryId is null;
    public double Share => maxCents <= 0 ? 0 : 100.0 * cents / maxCents;
    public string CountText => count == 1 ? "1 transaction" : $"{count} transactions";

    public string ChangeText
    {
        get
        {
            if (previousCents is not { } prev) return string.Empty;
            if (prev <= 0) return "new";
            var change = (double)(cents - prev) / prev;
            return Math.Abs(change) < 0.005 ? "same" : $"{(change > 0 ? "▲" : "▼")} {Math.Abs(change):P0}";
        }
    }

    public bool Matches(LedgerTxn t) => t.Category?.Id == categoryId &&
        (kind == CategoryRowKind.Income ? t.IncomeCents != 0 : t.SpendingCents != 0);
}

public sealed class CategoryTxnViewModel(LedgerTxn t, Func<LedgerTxn, Task> onChange)
{
    public string DateText => t.Date.ToString("MMM d", CultureInfo.CurrentCulture);
    public string Description => t.Description;
    public string AccountName => t.AccountName;
    public decimal Amount => t.AmountCents / 100m;
    public bool IsPositive => Amount > 0;
    public bool IsNegative => Amount < 0;
    public string SourceText => t.CategorySource switch
    {
        CategorySource.Manual => "Set manually",
        CategorySource.MerchantRule => "Your rule",
        CategorySource.Automatic or CategorySource.RecurringDeposit => "Automatic",
        _ => "",
    };
    public IAsyncRelayCommand ChangeCommand { get; } = new AsyncRelayCommand(() => onChange(t));
}

public sealed partial class ReviewMerchantViewModel : ViewModelBase
{
    private readonly UncategorizedMerchant _m;

    public ReviewMerchantViewModel(UncategorizedMerchant m, IReadOnlyList<CategoryOption> options, Func<ReviewMerchantViewModel, Task> onApply)
    {
        _m = m;
        Options = options.Where(o => o.Id is not null).ToArray();
        ApplyCommand = new AsyncRelayCommand(() => onApply(this), () => Choice is not null);
    }

    public string MerchantKey => _m.MerchantKey;
    public string Name => _m.ExampleDescription;
    public string Detail
    {
        get
        {
            var c = CultureInfo.CurrentCulture;
            var parts = new List<string> { _m.Count == 1 ? "1 transaction" : $"{_m.Count} transactions" };
            if (_m.SpendingCents > 0) parts.Add($"{(_m.SpendingCents / 100m).ToString("C", c)} spent");
            if (_m.IncomeCents > 0) parts.Add($"{(_m.IncomeCents / 100m).ToString("C", c)} received");
            parts.Add($"last {_m.LastDate:MMM d}");
            return string.Join("  •  ", parts);
        }
    }

    public IReadOnlyList<CategoryOption> Options { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private CategoryOption? _choice;

    public IAsyncRelayCommand ApplyCommand { get; }
}

public sealed class RuleViewModel(MerchantRule rule, Func<string, Task> onRemove)
{
    public string MerchantKey => rule.MerchantKey;
    public string CategoryText => rule.Category.DisplayName;
    public IAsyncRelayCommand RemoveCommand { get; } = new AsyncRelayCommand(() => onRemove(rule.MerchantKey));
}
