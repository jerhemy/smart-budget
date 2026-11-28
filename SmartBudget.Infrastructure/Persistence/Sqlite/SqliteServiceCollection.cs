using Microsoft.Extensions.DependencyInjection;
using SmartBudget.Domain.Abstractions.Infrastructure;
using SmartBudget.Infrastructure.Persistence;
using SmartBudget.Infrastructure.Persistence.Sqlite.Repository;

namespace SmartBudget.Infrastructure.Persistence.Sqlite;

public static class SqliteServiceCollection
{
    public static IServiceCollection AddSqlite(this IServiceCollection services)
    {
        services.AddSingleton<IDbInitializer, SqliteDbInitializer>();
        services.AddSingleton<SqliteConnectionFactory>();
        services.AddSingleton<IConnectionFactory>(sp => sp.GetRequiredService<SqliteConnectionFactory>());
        services.AddSingleton<IAccountRepository, AccountRepository>();
        services.AddSingleton<ITransactionRepository, TransactionRepository>();
        services.AddSingleton<IRecurringPreferencesRepository, RecurringPreferencesRepository>();
        services.AddSingleton<ICategoryRepository, CategoryRepository>();
        services.AddSingleton<IBudgetRepository, BudgetRepository>();
        return services;
    }
}

