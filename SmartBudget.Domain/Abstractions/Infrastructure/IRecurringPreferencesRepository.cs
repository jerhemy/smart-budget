namespace SmartBudget.Domain.Abstractions.Infrastructure;

/// <summary>
/// Remembers the user's choices about detected recurring series: which ones are left out of the forecast,
/// and which ones should be forecast at an amount the user set instead of the detected one.
/// </summary>
public interface IRecurringPreferencesRepository
{
    Task<IReadOnlySet<string>> GetExcludedKeysAsync(long accountId, CancellationToken ct);

    Task SetIncludedAsync(long accountId, string seriesKey, bool included, CancellationToken ct);

    /// <summary>Signed amounts (charges negative) the user set for future occurrences, by series key.</summary>
    Task<IReadOnlyDictionary<string, long>> GetAmountOverridesAsync(long accountId, CancellationToken ct);

    /// <summary>Set the forecast amount for a series, or clear it with <c>null</c> to go back to the detected amount.</summary>
    Task SetAmountOverrideAsync(long accountId, string seriesKey, long? amountCents, CancellationToken ct);
}
