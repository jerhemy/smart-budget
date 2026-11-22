namespace SmartBudget.Domain.Abstractions.Infrastructure;

/// <summary>Standing monthly budget amounts per category.</summary>
public interface IBudgetRepository
{
    /// <summary>Category id → monthly budget in cents.</summary>
    Task<IReadOnlyDictionary<long, long>> GetAllAsync(CancellationToken ct);

    /// <summary>Set or replace budgets; a null amount removes that category's budget.</summary>
    Task SetAsync(IReadOnlyDictionary<long, long?> budgets, CancellationToken ct);
}
