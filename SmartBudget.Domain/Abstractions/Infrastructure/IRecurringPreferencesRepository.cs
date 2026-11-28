namespace SmartBudget.Domain.Abstractions.Infrastructure;

/// <summary>Remembers which detected recurring series the user excluded from the forecast.</summary>
public interface IRecurringPreferencesRepository
{
    Task<IReadOnlySet<string>> GetExcludedKeysAsync(long accountId, CancellationToken ct);

    Task SetIncludedAsync(long accountId, string seriesKey, bool included, CancellationToken ct);
}
