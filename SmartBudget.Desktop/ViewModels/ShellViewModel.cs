using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using SmartBudget.Desktop.Services;
using SmartBudget.Infrastructure;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>Main window: side navigation + the active page (replaces MainForm + NavigationService).</summary>
public sealed partial class ShellViewModel : ViewModelBase, INavigator
{
    private readonly IServiceProvider _services;
    private readonly IAccountRepository _accounts;
    private readonly IDialogService _dialogs;

    private string _selectedNavId = "dashboard";
    private PageKey? _currentKey;
    private long? _lastAccountId;

    public ShellViewModel(IServiceProvider services, IAccountRepository accounts, IAppStateStore appState,
        IDialogService dialogs, UpdateViewModel updates, WatchFolderViewModel watch)
    {
        _services = services;
        Updates = updates;
        Watch = watch;
        _accounts = accounts;
        _dialogs = dialogs;

        appState.AccountsChanged += async (_, _) => await ReloadNavAsync();
        watch.Imported += async () => await RefreshDashboardAsync();
    }

    public WatchFolderViewModel Watch { get; }

    /// <summary>Shows a watch-folder import straight away when the dashboard is on screen.</summary>
    private async Task RefreshDashboardAsync()
    {
        if (_currentKey != PageKey.Dashboard || CurrentPage is not { } page) return;
        try
        {
            await page.OnNavigatedToAsync(new NavigationContext());
        }
        catch (Exception ex)
        {
            AppLog.Error("Shell", "Dashboard refresh after watch-folder import failed", ex);
        }
    }

    public ObservableCollection<NavEntryViewModel> NavEntries { get; } = [];

    public UpdateViewModel Updates { get; }

    [ObservableProperty] private PageViewModel? _currentPage;

    public async Task InitializeAsync()
    {
        await ReloadNavAsync();
        await NavigateAsync(PageKey.Dashboard, new NavigationContext());
    }

    private async Task ReloadNavAsync()
    {
        try
        {
            var accounts = await _accounts.GetAllAsync(CancellationToken.None);
            // SQLite can reuse a deleted account's id, so don't keep remembering it.
            if (accounts.All(a => a.Id != _lastAccountId)) _lastAccountId = null;

            var entries = new List<NavEntryViewModel>
            {
                new NavHeaderViewModel("Overview"),
                Item("dashboard", "Dashboard", "Dashboard", NavActionKind.Dashboard),
                Item("accounts", "All accounts", "Wallet", NavActionKind.Accounts),
                Item("utilization", "Credit utilization", "Scale", NavActionKind.CreditUtilization),
                Item("reports", "Reports", "Report", NavActionKind.Reports),
            };

            // Money you hold and money you owe are listed apart.
            var banks = accounts.Where(a => !a.IsCreditCard).ToArray();
            var cards = accounts.Where(a => a.IsCreditCard).ToArray();
            if (banks.Length > 0)
            {
                entries.Add(new NavHeaderViewModel("Accounts"));
                entries.AddRange(banks.Select(a => Item($"{a.Id}", a.Name, "Bank", NavActionKind.Account, a.Id)));
            }
            if (cards.Length > 0)
            {
                entries.Add(new NavHeaderViewModel("Credit cards"));
                entries.AddRange(cards.Select(a => Item($"{a.Id}", a.Name, "Card", NavActionKind.Account, a.Id)));
            }

            entries.Add(new NavHeaderViewModel("Plan"));
            entries.Add(Item("budget", "Budgets", "Budget", NavActionKind.Budgets));
            entries.Add(Item("recurring", "Recurring", "Repeat", NavActionKind.Recurring));
            entries.Add(Item("categories", "Categories", "Tag", NavActionKind.Categories));
            entries.Add(new NavHeaderViewModel("Data"));
            entries.Add(Item("import", "Import statements", "Upload", NavActionKind.Import));
            entries.Add(new NavHeaderViewModel("App"));
            entries.Add(Item("settings", "Settings", "Settings", NavActionKind.Settings));

            NavEntries.Clear();
            foreach (var e in entries)
                NavEntries.Add(e);
            UpdateSelection();
        }
        catch (Exception ex)
        {
            AppLog.Error("Shell", "Caught exception", ex);
            await _dialogs.ShowErrorAsync("Error loading accounts", ex.Message);
        }
    }

    private NavItemViewModel Item(string id, string text, string icon, NavActionKind? kind = null, object? payload = null) =>
        new(id, text, icon, kind, payload, OnNavItemInvokedAsync);

    private async Task OnNavItemInvokedAsync(NavItemViewModel item)
    {
        var navigated = item.Kind switch
        {
            NavActionKind.Dashboard => await NavigateAsync(PageKey.Dashboard, new NavigationContext()),
            NavActionKind.Reports => await NavigateAsync(PageKey.Reports, new NavigationContext()),
            NavActionKind.Accounts => await NavigateAsync(PageKey.Accounts, new NavigationContext()),
            NavActionKind.CreditUtilization => await NavigateAsync(PageKey.CreditUtilization, new NavigationContext()),
            NavActionKind.Import => await NavigateAsync(PageKey.Import, new NavigationContext()),
            NavActionKind.Account => await NavigateAsync(PageKey.Transactions, new NavigationContext(AccountId: _lastAccountId = (long)item.Payload!)),
            NavActionKind.Recurring => await NavigateAsync(PageKey.Recurring, new NavigationContext(AccountId: _lastAccountId)),
            NavActionKind.Categories => await NavigateAsync(PageKey.Categories, new NavigationContext()),
            NavActionKind.Budgets => await NavigateAsync(PageKey.Budgets, new NavigationContext()),
            NavActionKind.Settings => await NavigateAsync(PageKey.Settings, new NavigationContext()),
            _ => false,
        };

        if (navigated)
        {
            _selectedNavId = item.Id;
            UpdateSelection();
        }
    }

    private void UpdateSelection()
    {
        foreach (var item in NavEntries.OfType<NavItemViewModel>())
            item.IsSelected = item.Id == _selectedNavId;
    }

    public async Task NavigateToAsync(PageKey key, NavigationContext context)
    {
        if (key == PageKey.Transactions && context.AccountId is { } id) _lastAccountId = id;
        if (!await NavigateAsync(key, context)) return;

        _selectedNavId = key switch
        {
            PageKey.Dashboard => "dashboard",
            PageKey.Reports => "reports",
            PageKey.Accounts => "accounts",
            PageKey.CreditUtilization => "utilization",
            PageKey.Import => "import",
            PageKey.Recurring => "recurring",
            PageKey.Categories => "categories",
            PageKey.Budgets => "budget",
            PageKey.Settings => "settings",
            PageKey.Transactions => $"{context.AccountId}",
            _ => _selectedNavId,
        };
        UpdateSelection();
    }

    public async Task<bool> NavigateAsync(PageKey key, NavigationContext context)
    {
        if (CurrentPage is not null && _currentKey != key && !CurrentPage.CanNavigateAway())
            return false;

        var page = GetPage(key);
        _currentKey = key;
        CurrentPage = page;

        try
        {
            await page.OnNavigatedToAsync(context);
        }
        catch (Exception ex)
        {
            AppLog.Error("Shell", "Caught exception", ex);
            // The WinForms NavigationService swallowed these (fixes.md F-B9); surface them instead.
            await _dialogs.ShowErrorAsync($"Error opening {page.Title}", ex.Message);
        }

        return true;
    }

    private PageViewModel GetPage(PageKey key) => key switch
    {
        PageKey.Dashboard => _services.GetRequiredService<DashboardViewModel>(),
        PageKey.Reports => _services.GetRequiredService<ReportsViewModel>(),
        PageKey.Accounts => _services.GetRequiredService<AccountsViewModel>(),
        PageKey.CreditUtilization => _services.GetRequiredService<CreditUtilizationViewModel>(),
        PageKey.Transactions => _services.GetRequiredService<TransactionsViewModel>(),
        PageKey.Import => _services.GetRequiredService<ImportViewModel>(),
        PageKey.Recurring => _services.GetRequiredService<RecurringViewModel>(),
        PageKey.Categories => _services.GetRequiredService<CategoriesViewModel>(),
        PageKey.Budgets => _services.GetRequiredService<BudgetsViewModel>(),
        PageKey.Settings => _services.GetRequiredService<SettingsViewModel>(),
        _ => throw new InvalidOperationException($"No page registered for {key}"),
    };
}
