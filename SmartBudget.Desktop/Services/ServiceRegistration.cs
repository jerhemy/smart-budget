using Microsoft.Extensions.DependencyInjection;
using SmartBudget.Application;
using SmartBudget.Application.Abstractions;
using SmartBudget.Application.Dashboard;
using SmartBudget.Application.Services;
using SmartBudget.Desktop.ViewModels;
using SmartBudget.Infrastructure.Persistence.Sqlite;

namespace SmartBudget.Desktop.Services;

public static class ServiceRegistration
{
    public static ServiceProvider Build(AppSettings settings, ISettingsStore store, IDialogService dialogs)
    {
        var services = new ServiceCollection();

        services.AddSingleton(settings);
        services.AddSingleton(store);
        services.AddSingleton(dialogs);
        services.AddSingleton<IAppStateStore, AppStateStore>();

        // Application + infrastructure layers (unchanged from the WinForms app)
        services.AddSingleton<IStatementImportService, StatementImportService>();
        services.AddSingleton<CalendarDataService>();
        services.AddSingleton<RecurringService>();
        services.AddSingleton<DashboardService>();
        services.AddSingleton<CategoryService>();
        services.AddSingleton<BudgetService>();
        services.AddSingleton<ReportService>();
        services.AddSqlite();

        // Shell + pages. Pages are singletons so they keep state between visits.
        services.AddSingleton<WatchFolderService>();
        services.AddSingleton<WatchFolderViewModel>();
        services.AddSingleton<UpdateViewModel>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<INavigator>(sp => sp.GetRequiredService<ShellViewModel>());
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<ReportsViewModel>();
        services.AddSingleton<AccountsViewModel>();
        services.AddSingleton<CreditUtilizationViewModel>();
        services.AddSingleton<TransactionsViewModel>();
        services.AddSingleton<ImportViewModel>();
        services.AddSingleton<RecurringViewModel>();
        services.AddSingleton<CategoriesViewModel>();
        services.AddSingleton<BudgetsViewModel>();
        services.AddSingleton<SettingsViewModel>();

        return services.BuildServiceProvider();
    }
}
