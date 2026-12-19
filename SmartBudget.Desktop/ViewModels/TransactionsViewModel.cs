using SmartBudget.Domain.Accounts;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application.Categories;
using SmartBudget.Application.Models;
using SmartBudget.Application.Services;
using SmartBudget.Desktop.Services;
using SmartBudget.Domain.Abstractions.Infrastructure;
using SmartBudget.Infrastructure;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>Account calendar + day-detail panel (replaces TransactionsPage).</summary>
public sealed partial class TransactionsViewModel(
    CalendarDataService calendarData,
    ITransactionRepository transactions,
    IAccountRepository accounts,
    IDialogService dialogs,
    CategoryService categoryService,
    RecurringService recurring,
    IAppStateStore appState,
    INavigator navigator) : PageViewModel
{
    private long? _accountId;
    private IReadOnlyList<CalendarDayData> _monthData = [];
    private DateOnly? _dataHorizon;
    private CategoryResolver? _categories;

    public override string Title => "Transactions";

    /// <summary>Sun..Sat (or the culture's names), matching <see cref="DayOfWeek"/> order used by the grid.</summary>
    public IReadOnlyList<string> WeekdayNames { get; } = CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedDayNames;

    public ObservableCollection<CalendarDayViewModel> Days { get; } = [];
    public ObservableCollection<TransactionLineViewModel> DayTransactions { get; } = [];

    [ObservableProperty] private string _accountName = string.Empty;

    /// <summary>The bank's label for a renamed account ("CHECKING - *****6789"); null when the name is still the original.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderSubtitle))]
    private string? _originalAccountName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderSubtitle), nameof(HasCreditLimitSetting))]
    private bool _isCreditCard;

    /// <summary>A card with no preset limit: no limit to enter.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderSubtitle), nameof(HasCreditLimitSetting))]
    private bool _isChargeCard;

    public bool HasCreditLimitSetting => IsCreditCard && !IsChargeCard;

    /// <summary>Under the account name: "Credit card", the name it was imported as when renamed, or both.</summary>
    public string? HeaderSubtitle
    {
        get
        {
            if (!IsCreditCard) return OriginalAccountName;
            var parts = new List<string> { IsChargeCard ? "Charge card" : "Credit card" };
            if (CreditLimit is { } limit) parts.Add($"{limit.ToString("C0", CultureInfo.CurrentCulture)} limit");
            if (OriginalAccountName is { } original) parts.Add(original);
            return string.Join("  •  ", parts);
        }
    }

    // ---- The bank's website, so downloading a statement is one click away ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWebsite), nameof(WebsiteTip))]
    private string? _websiteUrl;

    public bool HasWebsite => WebsiteUrl is not null;
    public string? WebsiteTip => WebsiteUrl is { } url ? $"Open {new Uri(url).Host} in your browser" : null;

    /// <summary>What is typed in the website box.</summary>
    [ObservableProperty] private string _websiteText = string.Empty;
    [ObservableProperty] private string? _websiteMessage;

    [RelayCommand]
    private async Task OpenWebsiteAsync()
    {
        if (!LinkOpener.Open(WebsiteUrl))
            await dialogs.ShowErrorAsync("Could not open the website", "The browser could not be started for this address.");
    }

    /// <summary>Saves what is in the website box; an empty box removes the link.</summary>
    [RelayCommand]
    private async Task SaveWebsiteAsync()
    {
        if (_accountId is not { } id) return;

        string? url = null;
        if (WebsiteText.Trim().Length > 0)
        {
            url = Account.NormalizeWebsite(WebsiteText);
            if (url is null)
            {
                WebsiteMessage = "Enter a web address, such as mybank.com/login.";
                return;
            }
        }

        try
        {
            await accounts.SetWebsiteAsync(id, url, CancellationToken.None);
            if (_accountId != id) return;

            ShowAccountKind(await accounts.GetByIdAsync(id, CancellationToken.None));
            WebsiteMessage = url is null ? "Link removed." : "Saved. The Website button beside Rename opens it.";
        }
        catch (Exception ex)
        {
            AppLog.Error("Transactions", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error saving the website", ex.Message);
        }
    }

    /// <summary>The saved credit limit of this card, or null when none is set.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderSubtitle))]
    private decimal? _creditLimit;

    /// <summary>What is typed in the credit limit box.</summary>
    [ObservableProperty] private string _creditLimitText = string.Empty;
    [ObservableProperty] private string? _creditLimitMessage;

    // ---- Account settings: how this account is treated ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKindAutomatic), nameof(IsKindBank), nameof(IsKindCreditCard), nameof(IsKindChargeCard))]
    private AccountKind? _kindSetting;

    public bool IsKindAutomatic => KindSetting is null;
    public bool IsKindBank => KindSetting == AccountKind.Bank;
    public bool IsKindCreditCard => KindSetting == AccountKind.CreditCard;
    public bool IsKindChargeCard => KindSetting == AccountKind.ChargeCard;

    /// <summary>What "Automatic" currently resolves to, e.g. "Automatic: credit card, from the statement type".</summary>
    [ObservableProperty] private string _detectedKindText = string.Empty;
    [ObservableProperty] private int _rowCount = 5;

    /// <summary>Shown above the grid when the month contains projected (forecast) days.</summary>
    [ObservableProperty] private string? _forecastNote;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MonthTitle))]
    private DateOnly _displayedMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public string MonthTitle => DisplayedMonth.ToString("MMMM yyyy");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDayPanelOpen), nameof(DayHeader))]
    [NotifyCanExecuteChangedFor(nameof(AddTransactionCommand))]
    private CalendarDayViewModel? _selectedDay;

    public bool IsDayPanelOpen => SelectedDay is not null;
    public string DayHeader => SelectedDay?.Date.ToString("dddd, MMMM d, yyyy") ?? string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditTransactionCommand), nameof(DeleteTransactionCommand), nameof(CategorizeTransactionCommand))]
    private TransactionLineViewModel? _selectedDayTransaction;

    partial void OnSelectedDayTransactionChanged(TransactionLineViewModel? oldValue, TransactionLineViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null) newValue.IsSelected = true;
    }

    public override async Task OnNavigatedToAsync(NavigationContext context)
    {
        _accountId = context.AccountId;
        if (_accountId is null) return;

        var account = await accounts.GetByIdAsync(_accountId.Value, CancellationToken.None);
        AccountName = account?.Name ?? "Transactions";
        OriginalAccountName = account is { IsRenamed: true } ? account.OriginalName : null;
        ShowAccountKind(account);

        SelectedDay = null;
        if (context.Payload is FocusDate focus)
            await JumpToDayAsync(focus.Date, focus.TransactionId);
        else
            await LoadMonthAsync(new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1));
    }

    [RelayCommand]
    private Task PreviousMonthAsync() => ChangeMonthAsync(DisplayedMonth.AddMonths(-1));

    [RelayCommand]
    private Task NextMonthAsync() => ChangeMonthAsync(DisplayedMonth.AddMonths(1));

    [RelayCommand]
    private Task GoToTodayAsync() => ChangeMonthAsync(new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1));

    private async Task ChangeMonthAsync(DateOnly month)
    {
        SelectedDay = null;
        await LoadMonthAsync(month);
    }

    private async Task LoadMonthAsync(DateOnly month)
    {
        if (_accountId is null) return;

        try
        {
            _dataHorizon = await transactions.GetLastPostedDateAsync(_accountId.Value, CancellationToken.None);
            var snapshot = await recurring.GetSnapshotAsync(_accountId.Value, CancellationToken.None);
            _categories = await categoryService.GetResolverAsync([snapshot], CancellationToken.None);
            _monthData = await calendarData.GetMonthAsync(_accountId.Value, month.Year, month.Month, CancellationToken.None);
            DisplayedMonth = month;
            BuildGrid();
        }
        catch (Exception ex)
        {
            AppLog.Error("Transactions", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error loading transactions", ex.Message);
        }
    }

    private void BuildGrid()
    {
        var first = DisplayedMonth;
        var daysInMonth = DateTime.DaysInMonth(first.Year, first.Month);
        var startOffset = (int)first.DayOfWeek;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var lookup = _monthData.ToDictionary(d => d.Date);

        RowCount = (int)Math.Ceiling((startOffset + daysInMonth) / 7.0);

        Days.Clear();
        for (var i = 0; i < RowCount * 7; i++)
        {
            var date = first.AddDays(i - startOffset);
            var inMonth = date.Month == first.Month && date.Year == first.Year;

            Days.Add(inMonth && lookup.TryGetValue(date, out var data)
                ? new CalendarDayViewModel(date, true, date == today, IsForecastDate(date), data.EndingBalanceCents,
                    data.DepositsCents, data.ChargesCents, data.Transactions, Categorize, SelectDay)
                {
                    IsCreditCard = IsCreditCard,
                    CreditLimit = IsCreditCard ? CreditLimit : null,
                }
                : new CalendarDayViewModel(date, inMonth, date == today, false, null, 0, 0, [], Categorize, SelectDay));
        }

        ForecastNote = _dataHorizon is { } h && Days.Any(d => d.IsInMonth && d.IsForecast)
            ? $"Statements end {h:MMM d, yyyy}. Later balances (≈) and italic items are projected from recurring transactions."
            : null;
    }

    private bool IsForecastDate(DateOnly date) => _dataHorizon is { } h && date > h;

    private ResolvedCategory Categorize(Domain.Transactions.TransactionRow row) =>
        row.Source == RecurringService.ProjectedSource || _categories is null
            ? ResolvedCategory.None
            : _categories.Resolve(row.Id, row.Description ?? "", row.AmountCents, row.CategoryId);

    private void SelectDay(CalendarDayViewModel day, TransactionLineViewModel? line)
    {
        // Clicking a day in the neighbouring month jumps to that month (the WinForms calendar ignored these).
        if (!day.IsInMonth)
        {
            _ = JumpToDayAsync(day.Date, transactionId: null);
            return;
        }

        if (SelectedDay is not null) SelectedDay.IsSelected = false;
        day.IsSelected = true;
        SelectedDay = day;

        SelectedDayTransaction = null;
        DayTransactions.Clear();
        foreach (var t in day.Lines)
            DayTransactions.Add(t);

        SelectedDayTransaction = line;
    }

    private async Task JumpToDayAsync(DateOnly date, long? transactionId)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        if (month != DisplayedMonth)
            await LoadMonthAsync(month);
        else
            await LoadMonthAsync(DisplayedMonth); // refresh after an edit

        var day = Days.FirstOrDefault(d => d.Date == date && d.IsInMonth);
        if (day is null) return;
        SelectDay(day, day.Lines.FirstOrDefault(l => l.Id == transactionId));
    }

    [RelayCommand]
    private void CloseDayPanel()
    {
        if (SelectedDay is not null) SelectedDay.IsSelected = false;
        SelectedDayTransaction = null;
        SelectedDay = null;
    }

    private bool CanAddTransaction() => SelectedDay is not null;

    [RelayCommand(CanExecute = nameof(CanAddTransaction))]
    private async Task AddTransactionAsync()
    {
        if (_accountId is null || SelectedDay is null) return;

        var date = SelectedDay.Date;
        var editor = new TransactionEditorViewModel(transactions, _accountId.Value, date,
            await categoryService.GetCategoriesAsync(CancellationToken.None));
        if (!await dialogs.ShowTransactionEditorAsync(editor)) return;

        await JumpToDayAsync(date, transactionId: null);
    }

    private bool CanModifySelected() => SelectedDayTransaction is { IsManual: true };

    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    private async Task EditTransactionAsync()
    {
        if (_accountId is null || SelectedDayTransaction is not { IsManual: true } line) return;

        var tx = await transactions.GetByIdAsync(line.Id, CancellationToken.None);
        if (tx is null) return;

        var editor = new TransactionEditorViewModel(
            transactions, _accountId.Value, tx.Date, await categoryService.GetCategoriesAsync(CancellationToken.None),
            tx.Id, tx.Description, tx.Memo, tx.AmountCents / 100m, tx.CategoryId);
        if (!await dialogs.ShowTransactionEditorAsync(editor)) return;

        // The date may have changed, so follow the transaction to its (possibly new) day.
        var updated = await transactions.GetByIdAsync(tx.Id, CancellationToken.None);
        await JumpToDayAsync(updated?.Date ?? tx.Date, tx.Id);
    }

    private bool CanCategorizeSelected() => SelectedDayTransaction is { IsProjected: false };

    /// <summary>Pick a category for the selected transaction (any source), optionally for the whole merchant.</summary>
    [RelayCommand(CanExecute = nameof(CanCategorizeSelected))]
    private async Task CategorizeTransactionAsync()
    {
        if (SelectedDayTransaction is not { IsProjected: false } line) return;

        var vm = new CategorizeViewModel(line.Description, line.Amount, line.Date,
            await categoryService.GetCategoriesAsync(CancellationToken.None), line.Category.Category?.Id);
        if (!await dialogs.ShowCategorizeAsync(vm)) return;

        await categoryService.CategorizeAsync(line.Id, line.Description, vm.Selected.Id, vm.ApplyToMerchant, CancellationToken.None);
        await JumpToDayAsync(line.Date, line.Id);
    }

    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    private async Task DeleteTransactionAsync()
    {
        if (SelectedDayTransaction is not { IsManual: true } line) return;

        if (!await dialogs.ConfirmAsync("Delete Transaction", $"Are you sure you want to delete \"{line.Description}\"?"))
            return;

        await transactions.DeleteByIdAsync(line.Id, CancellationToken.None);
        await JumpToDayAsync(line.Date, transactionId: null);
    }

    [RelayCommand]
    private async Task RenameAccountAsync()
    {
        if (_accountId is not { } id) return;

        try
        {
            if (await accounts.GetByIdAsync(id, CancellationToken.None) is not { } account) return;

            var original = account.OriginalName;
            var entered = await dialogs.PromptAsync("Rename Account",
                "Give this account your own label. Future statements for it still import into the same account." +
                (original is null ? "" : $"\n\nOriginal name: {original}\nLeave the box empty to go back to it."),
                account.Name);
            if (entered is null) return; // cancelled

            // An empty box means "back to the original"; with no original to go back to, it changes nothing.
            var name = entered.Trim() is { Length: > 0 } typed ? typed : original;
            if (name is null || name == account.Name) return;

            await accounts.RenameAsync(id, name, CancellationToken.None);
            if (_accountId == id)
            {
                AccountName = name;
                OriginalAccountName = name == original ? null : original;
            }
            appState.NotifyAccountsChanged();
        }
        catch (Exception ex)
        {
            AppLog.Error("Transactions", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error renaming account", ex.Message);
        }
    }

    private void ShowAccountKind(Account? account)
    {
        IsCreditCard = account is { IsCreditCard: true };
        IsChargeCard = account is { IsChargeCard: true };
        KindSetting = account?.KindOverride;
        CreditLimit = account?.EffectiveCreditLimitCents / 100m;
        CreditLimitText = account?.CreditLimitCents is > 0 and var cents
            ? (cents / 100m).ToString("0.##", CultureInfo.CurrentCulture)
            : string.Empty;
        CreditLimitMessage = null;
        WebsiteUrl = Account.NormalizeWebsite(account?.WebsiteUrl);
        WebsiteText = WebsiteUrl ?? string.Empty;
        WebsiteMessage = null;
        DetectedKindText = account is null
            ? string.Empty
            : account.ExternalKey is null
                ? "This account was added by hand, so there are no statements to go by: Automatic means bank account."
            : account.DetectedKind == AccountKind.CreditCard
                ? "Automatic currently means credit card: its statements are for a credit card or line of credit."
                : "Automatic currently means bank account: that is what its statements say.";
    }

    /// <param name="kind">"Bank", "CreditCard", or "Automatic" to follow the statement type again.</param>
    [RelayCommand]
    private async Task SetAccountKindAsync(string kind)
    {
        if (_accountId is not { } id) return;

        try
        {
            AccountKind? chosen = Enum.TryParse<AccountKind>(kind, out var k) ? k : null;
            if (chosen == KindSetting) return;

            await accounts.SetKindAsync(id, chosen, CancellationToken.None);
            if (_accountId == id)
            {
                ShowAccountKind(await accounts.GetByIdAsync(id, CancellationToken.None));

                await RedrawMonthAsync();
            }
            appState.NotifyAccountsChanged(); // the sidebar lists bank accounts and credit cards apart
        }
        catch (Exception ex)
        {
            AppLog.Error("Transactions", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error changing the account type", ex.Message);
        }
    }

    /// <summary>Saves what is in the credit limit box; an empty box removes the limit.</summary>
    [RelayCommand]
    private async Task SaveCreditLimitAsync()
    {
        if (_accountId is not { } id) return;

        long? cents = null;
        var typed = CreditLimitText.Trim();
        if (typed.Length > 0)
        {
            if (!decimal.TryParse(typed, NumberStyles.Currency, CultureInfo.CurrentCulture, out var amount)
                || amount <= 0 || amount > 100_000_000m)
            {
                CreditLimitMessage = "Enter the limit as an amount above zero, such as 5000.";
                return;
            }
            cents = (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
        }

        try
        {
            await accounts.SetCreditLimitAsync(id, cents, CancellationToken.None);
            if (_accountId != id) return;

            ShowAccountKind(await accounts.GetByIdAsync(id, CancellationToken.None));
            CreditLimitMessage = cents is null ? "Limit removed." : "Saved. Available credit is shown beside the balance owed.";
            await RedrawMonthAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Transactions", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error saving the credit limit", ex.Message);
        }
    }

    /// <summary>Day figures depend on the account's kind and limit: redraw, keeping the open day open.</summary>
    private Task RedrawMonthAsync() =>
        SelectedDay is { } day ? JumpToDayAsync(day.Date, transactionId: null) : LoadMonthAsync(DisplayedMonth);

    [RelayCommand]
    private async Task DeleteAccountAsync()
    {
        // Captured up front: this page is a singleton, so _accountId follows the side navigation.
        if (_accountId is not { } id) return;

        try
        {
            if (await accounts.GetByIdAsync(id, CancellationToken.None) is not { } account) return;
            var count = await accounts.CountTransactionsAsync(id, CancellationToken.None);

            var message =
                $"Permanently delete \"{account.Name}\"?\n\n" +
                $"This removes the account, its {count:N0} transaction{(count == 1 ? "" : "s")} and all of its other records. " +
                "Categories, merchant rules and budgets are shared between accounts, so they are kept.\n\n" +
                "Transfers between this account and your others will start counting as income or spending " +
                "unless they have a transfer category.\n\n" +
                "This can't be undone.";
            if (!await dialogs.ConfirmDestructiveAsync("Delete Account", message, "Delete account")) return;

            await accounts.DeleteAsync(id, CancellationToken.None);
            appState.NotifyAccountsChanged();
            await navigator.NavigateToAsync(PageKey.Dashboard, new NavigationContext());
        }
        catch (Exception ex)
        {
            AppLog.Error("Transactions", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error deleting account", ex.Message);
        }
    }
}
