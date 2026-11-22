using SmartBudget.Application.Models;
using SmartBudget.Domain;
using SmartBudget.Domain.Abstractions.Infrastructure;
using SmartBudget.Domain.Transactions;
using SmartBudget.Infrastructure;
using CalendarDayData = SmartBudget.Application.Models.CalendarDayData;

namespace SmartBudget.Application.Services;

public class CalendarDataService(
    IAccountRepository accounts,
    ITransactionRepository transactions,
    RecurringService recurring)
{
    /// <summary>
    /// Balance at the start of the month: opening balance + real transactions before it
    /// + projected recurring items between the last statement date and the month start.
    /// (Was stubbed to return 0 — fixes.md F-A4.)
    /// </summary>
    public async Task<long> GetPreviousBalance(long accountId, int year, int month, CancellationToken ct)
    {
        var monthStart = new DateOnly(year, month, 1);
        var account = await accounts.GetByIdAsync(accountId, ct)
            ?? throw new InvalidOperationException($"Account {accountId} not found.");

        var normalTxns = await transactions.GetSumBeforeDateAsync(accountId, monthStart, ct);
        var projected = await recurring.ProjectAsync(accountId, DateOnly.MinValue, monthStart, ct);

        return account.OpeningBalanceCents + normalTxns + projected.Sum(t => t.AmountCents);
    }

    public async Task<IReadOnlyList<CalendarDayData>> GetMonthAsync(long accountId, int year, int month, CancellationToken ct)
    {
        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = monthStart.AddMonths(1);

        var account = await accounts.GetByIdAsync(accountId, ct)
            ?? throw new InvalidOperationException($"Account {accountId} not found.");

        var snapshot = await recurring.GetSnapshotAsync(accountId, ct);

        var sumBefore = await transactions.GetSumBeforeDateAsync(accountId, monthStart, ct);
        var projectedBefore = RecurringService.Project(snapshot, DateOnly.MinValue, monthStart).Sum(t => t.AmountCents);

        var running = account.OpeningBalanceCents + sumBefore + projectedBefore;

        var normalTxns = await transactions.GetForRangeAsync(accountId, monthStart, monthEnd, ct);

        // Projected rows only exist after the last imported transaction, so they never duplicate real ones.
        // (The old description-based de-dupe dropped distinct rows that shared a name — fixes.md F-B11.)
        var recurringTxns = RecurringService.Project(snapshot, monthStart, monthEnd);

        var txns = normalTxns.Concat(recurringTxns);

        var byDay = txns.GroupBy(t => t.Date).ToDictionary(g => g.Key, g => (IReadOnlyList<TransactionRow>)g.ToList());

        var daysInMonth = DateTime.DaysInMonth(year, month);
        var result = new List<CalendarDayData>(daysInMonth);

        for (int d = 1; d <= daysInMonth; d++)
        {
            var date = new DateOnly(year, month, d);

            if (!byDay.TryGetValue(date, out var dayTxns))
                dayTxns = Array.Empty<TransactionRow>();

            long deposits = 0, charges = 0, total = 0;

            foreach (var t in dayTxns)
            {
                total += t.AmountCents;
                if (t.AmountCents >= 0) deposits += t.AmountCents;
                else charges += -t.AmountCents;
            }

            running += total;

            result.Add(new CalendarDayData(
                date,
                deposits,
                charges,
                total,
                running,
                dayTxns));
        }

        return result;
    }
}
