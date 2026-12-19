using SmartBudget.Application.Recurring;
using SmartBudget.Application.Services;
using SmartBudget.Domain.Abstractions.Infrastructure;
using SmartBudget.Domain.Accounts;
using SmartBudget.Domain.Models;
using SmartBudget.Domain.Transactions;
using SmartBudget.Infrastructure;

namespace SmartBudget.Tests;

public class RecurringServiceTests
{
    private const long AccountId = 7;

    /// <summary>Eight monthly rent payments (Jan–Aug 2025, on the 3rd) plus one paycheck; statements end Aug 20.</summary>
    private static FakeTransactions History()
    {
        var rows = Enumerable.Range(0, 8)
            .Select(i => new TransactionRow(i + 1, new DateOnly(2025, 1 + i, 3), "RENT ONLINE PMT", "", -100000, "Qfx"))
            .Append(new TransactionRow(100, new DateOnly(2025, 8, 20), "BONUS", "", 50000, "Qfx"))
            .ToList();
        return new FakeTransactions(rows);
    }

    [Fact]
    public async Task Projects_only_after_the_last_statement_date_and_respects_exclusions()
    {
        var prefs = new FakePreferences();
        var service = new RecurringService(History(), prefs);

        var snapshot = await service.GetSnapshotAsync(AccountId, default);
        Assert.Equal(new DateOnly(2025, 8, 20), snapshot.DataHorizon);
        var rent = Assert.Single(snapshot.Series);
        Assert.True(rent.IsForecast);

        var projected = await service.ProjectAsync(AccountId, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 1), default);
        Assert.Equal([9, 10, 11], projected.Select(p => p.Date.Month));
        Assert.All(projected, p =>
        {
            Assert.Equal(RecurringService.ProjectedSource, p.Source);
            Assert.True(p.Id < 0);
            Assert.Equal(-100000, p.AmountCents);
        });

        await service.SetIncludedAsync(AccountId, rent.Series.Key, included: false, default);
        Assert.Empty(await service.ProjectAsync(AccountId, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 1), default));
    }

    [Fact]
    public async Task Amount_override_changes_future_occurrences_until_cleared()
    {
        var service = new RecurringService(History(), new FakePreferences());
        var key = Assert.Single((await service.GetSnapshotAsync(AccountId, default)).Series).Series.Key;
        var from = new DateOnly(2025, 1, 1);
        var to = new DateOnly(2025, 12, 1);

        await service.SetAmountOverrideAsync(AccountId, key, -120000, default);

        var rent = Assert.Single((await service.GetSnapshotAsync(AccountId, default)).Series);
        Assert.True(rent.IsAmountOverridden);
        Assert.Equal(-120000, rent.Series.AmountCents);
        Assert.Equal(-100000, rent.DetectedAmountCents);
        Assert.Equal(-1200m, rent.Series.MonthlyEquivalent);
        Assert.All(await service.ProjectAsync(AccountId, from, to, default), p => Assert.Equal(-120000, p.AmountCents));

        await service.SetAmountOverrideAsync(AccountId, key, null, default);

        rent = Assert.Single((await service.GetSnapshotAsync(AccountId, default)).Series);
        Assert.False(rent.IsAmountOverridden);
        Assert.All(await service.ProjectAsync(AccountId, from, to, default), p => Assert.Equal(-100000, p.AmountCents));
    }

    [Fact]
    public async Task Projection_is_capped_twelve_months_past_the_statements()
    {
        var service = new RecurringService(History(), new FakePreferences());
        var projected = await service.ProjectAsync(AccountId, DateOnly.MinValue, new DateOnly(2030, 1, 1), default);

        Assert.Equal(12, projected.Count);
        Assert.True(projected[^1].Date <= new DateOnly(2026, 8, 21));
    }

    [Fact]
    public async Task Calendar_running_balance_includes_projected_items_before_the_month()
    {
        var txns = History();
        var recurring = new RecurringService(txns, new FakePreferences());
        var calendar = new CalendarDataService(new FakeAccounts(openingCents: 1_000_000), txns, recurring);

        // Real history: 10,000.00 opening − 8 × 1,000 rent + 500 bonus = 2,500.00 at Aug 20.
        // Projected: rent in Sep and Oct before November → 500.00 entering November, rent again in November.
        var november = await calendar.GetMonthAsync(AccountId, 2025, 11, default);
        var rentDay = november.Single(d => d.Transactions.Count > 0);

        Assert.Equal(RecurringService.ProjectedSource, Assert.Single(rentDay.Transactions).Source);
        Assert.Equal(50000, november[0].EndingBalanceCents);
        Assert.Equal(-50000, november[^1].EndingBalanceCents);
        Assert.Equal(50000, await calendar.GetPreviousBalance(AccountId, 2025, 11, default));
    }

    [Fact]
    public void Each_projected_occurrence_carries_its_own_series_when_names_match()
    {
        static RecurringSeries Series(string key, RecurringCadence cadence, int day) => new(
            key, "SAME NAME", RecurringKind.Bill, cadence, -1000, 1, 6,
            new DateOnly(2025, 3, day), new DateOnly(2025, 8, day), [day], [], "");

        var snapshot = new RecurringSnapshot(AccountId, new DateOnly(2025, 8, 20),
        [
            new RecurringSeriesStatus(Series("a", RecurringCadence.Monthly, 10), IsActive: true, IsIncluded: true),
            new RecurringSeriesStatus(Series("b", RecurringCadence.Weekly, 15), IsActive: true, IsIncluded: true),
        ]);

        var occurrences = RecurringService.ProjectOccurrences(snapshot, new DateOnly(2025, 8, 21), new DateOnly(2025, 9, 21));

        Assert.Equal(["a"], occurrences.Where(o => o.Series.Cadence == RecurringCadence.Monthly).Select(o => o.Series.Key).Distinct());
        Assert.Equal(5, occurrences.Count(o => o.Series.Key == "b")); // weekly from Aug 15: Aug 22 … Sep 19
        Assert.Equal(occurrences.Count, RecurringService.Project(snapshot, new DateOnly(2025, 8, 21), new DateOnly(2025, 9, 21)).Count);
    }

    // ---------------- fakes ----------------

    private sealed class FakePreferences : IRecurringPreferencesRepository
    {
        private readonly HashSet<string> _excluded = new(StringComparer.Ordinal);

        public Task<IReadOnlySet<string>> GetExcludedKeysAsync(long accountId, CancellationToken ct) =>
            Task.FromResult<IReadOnlySet<string>>(_excluded.ToHashSet());

        public Task SetIncludedAsync(long accountId, string seriesKey, bool included, CancellationToken ct)
        {
            if (included) _excluded.Remove(seriesKey); else _excluded.Add(seriesKey);
            return Task.CompletedTask;
        }

        private readonly Dictionary<string, long> _amounts = new(StringComparer.Ordinal);

        public Task<IReadOnlyDictionary<string, long>> GetAmountOverridesAsync(long accountId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, long>>(new Dictionary<string, long>(_amounts));

        public Task SetAmountOverrideAsync(long accountId, string seriesKey, long? amountCents, CancellationToken ct)
        {
            if (amountCents is { } a) _amounts[seriesKey] = a; else _amounts.Remove(seriesKey);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAccounts(long openingCents) : IAccountRepository
    {
        private Account Account => new() { Id = AccountId, Name = "Checking", CurrencyCode = "USD", OpeningBalanceCents = openingCents };
        public Task<Account?> GetByIdAsync(long accountId, CancellationToken ct) => Task.FromResult<Account?>(Account);
        public Task<IReadOnlyList<Account>> GetAllAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Account>>([Account]);
        public Task<int> BulkInsertAsync(IReadOnlyList<Account> accounts, CancellationToken ct) => throw new NotSupportedException();
        public Task<Account?> GetByExternalKeyAsync(string externalKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> UpsertAsync(long accountId, string accountName, CancellationToken ct) => throw new NotSupportedException();
        public Task<Account> CreateForImportAsync(string accountName, string externalKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<Account> CreateManualAsync(string accountName, AccountKind kind, long openingBalanceCents, long? creditLimitCents, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> RenameAsync(long accountId, string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SetKindAsync(long accountId, AccountKind? kind, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SetWebsiteAsync(long accountId, string? url, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SetCreditLimitAsync(long accountId, long? limitCents, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> CountTransactionsAsync(long accountId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(long accountId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FakeTransactions(List<TransactionRow> rows) : ITransactionRepository
    {
        public Task<DateOnly?> GetLastPostedDateAsync(long accountId, CancellationToken ct) =>
            Task.FromResult<DateOnly?>(rows.Count == 0 ? null : rows.Max(r => r.Date));

        public Task<long> GetSumBeforeDateAsync(long accountId, DateOnly before, CancellationToken ct) =>
            Task.FromResult(rows.Where(r => r.Date < before).Sum(r => r.AmountCents));

        public Task<IReadOnlyList<TransactionRow>> GetForRangeAsync(long accountId, DateOnly start, DateOnly end, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TransactionRow>>(rows.Where(r => r.Date >= start && r.Date < end).OrderBy(r => r.Date).ToList());

        public Task<long> GetTotal(DateOnly before, CancellationToken ct) => GetSumBeforeDateAsync(AccountId, before, ct);

        public Task<long> SaveManualAsync(long? id, long accountId, DateOnly date, string description, string? memo, decimal amount, long? categoryId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> UpsertTransactionAsync(long? id, long accountId, DateOnly date, string title, string description, decimal amount, string type, CancellationToken ct) => throw new NotSupportedException();
        public Task UpdateDateAsync(long transactionId, DateOnly newDate, CancellationToken ct) => throw new NotSupportedException();
        public Task<InsertImportedResult> InsertImportedAsync(long accountId, string source, IReadOnlyList<ImportedTransaction> parsed, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> BulkInsertAsync(IReadOnlyList<Transaction> items, CancellationToken ct) => throw new NotSupportedException();
        public Task<TransactionRow?> GetByIdAsync(long transactionId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> DeleteByIdAsync(long transactionId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> DeleteByAccountIdAsync(long accountId, CancellationToken ct) => throw new NotSupportedException();
    }
}
