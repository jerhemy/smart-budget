using SmartBudget.Application.Categories;
using SmartBudget.Domain.Categories;

namespace SmartBudget.Application.Dashboard;

/// <summary>A real transaction from any account, flattened for dashboard analytics.</summary>
public sealed record LedgerTxn(
    long Id,
    long AccountId,
    string AccountName,
    DateOnly Date,
    string Description,
    long AmountCents,
    string Source)
{
    /// <summary>Matched as money moving between two of the user's own accounts: not income and not spending.</summary>
    public bool IsTransfer { get; init; }

    /// <summary>Category the user chose for this specific transaction (stored on the row).</summary>
    public long? ExplicitCategoryId { get; init; }

    public Category? Category { get; init; }
    public CategorySource CategorySource { get; init; } = CategorySource.None;

    /// <summary>Left out of income and spending: a matched transfer or a Transfer-kind category (savings, transfers).</summary>
    public bool IsExcluded => IsTransfer || Category?.Kind == CategoryKind.Transfer;

    /// <summary>
    /// What this transaction adds to income. Income categories count with their sign (a payroll reversal reduces
    /// income); expense categories never count as income; uncategorised deposits do.
    /// </summary>
    public long IncomeCents => IsExcluded ? 0 : Category?.Kind switch
    {
        CategoryKind.Income => AmountCents,
        CategoryKind.Expense => 0,
        _ => Math.Max(AmountCents, 0),
    };

    /// <summary>
    /// What this transaction adds to spending (positive = spent). A refund in an expense category reduces that
    /// category's spending instead of counting as income; uncategorised charges count as spending.
    /// </summary>
    public long SpendingCents => IsExcluded ? 0 : Category?.Kind switch
    {
        CategoryKind.Expense => -AmountCents,
        CategoryKind.Income => 0,
        _ => Math.Max(-AmountCents, 0),
    };

    public bool IsIncome => IncomeCents > 0;
    public bool IsSpending => SpendingCents > 0;
}

/// <param name="CategoryId">Null for uncategorised spending.</param>
public sealed record CategorySpend(long? CategoryId, string Name, string GroupName, long SpendingCents, long PreviousSpendingCents, int Count);

public sealed record MonthCashFlow(DateOnly Month, long IncomeCents, long SpendingCents)
{
    public long NetCents => IncomeCents - SpendingCents;
}

/// <param name="SpendingCents">Positive number.</param>
public sealed record PeriodSummary(DateOnly Start, DateOnly End, long IncomeCents, long SpendingCents)
{
    public long NetCents => IncomeCents - SpendingCents;

    /// <summary>Share of income kept, or null when there was no income.</summary>
    public double? SavingsRate => IncomeCents > 0 ? (double)NetCents / IncomeCents : null;
}

public sealed record MerchantSpend(string Key, string Name, long SpendingCents, long PreviousSpendingCents, int Count);

public static class LedgerAnalytics
{
    /// <summary>
    /// Pairs a charge in one account with a deposit of the same amount in a different account within
    /// <paramref name="windowDays"/> days, and marks both as transfers. Transfers to accounts that
    /// aren't in the app can't be matched and still count as spending.
    /// Apply categories first: initial balances and known income (payroll, interest, a refund, or anything the
    /// user filed as income) are never paired, so a paycheck can't be mistaken for the other half of a
    /// same-sized bill payment from another account. A recurring deposit only guessed to be pay can still pair,
    /// because a monthly transfer from another of the user's accounts looks just like one.
    /// </summary>
    public static IReadOnlyList<LedgerTxn> MarkTransfers(IReadOnlyList<LedgerTxn> txns, int windowDays = 3)
    {
        static bool CanPair(LedgerTxn t) =>
            t.Category is not { IsInitialBalance: true }
            && !(t.Category?.Kind == CategoryKind.Income && t.CategorySource != CategorySource.RecurringDeposit);

        var depositsByAmount = txns
            .Where(t => t.AmountCents > 0 && CanPair(t))
            .GroupBy(t => t.AmountCents)
            .ToDictionary(g => g.Key, g => g.ToList());

        var matched = new HashSet<long>();
        foreach (var charge in txns.Where(t => t.AmountCents < 0 && CanPair(t)).OrderBy(t => t.Date).ThenBy(t => t.Id))
        {
            if (!depositsByAmount.TryGetValue(-charge.AmountCents, out var candidates)) continue;

            var match = candidates
                .Where(d => d.AccountId != charge.AccountId && !matched.Contains(d.Id))
                .Select(d => (d, gap: Math.Abs(d.Date.DayNumber - charge.Date.DayNumber)))
                .Where(x => x.gap <= windowDays)
                .OrderBy(x => x.gap).ThenBy(x => x.d.Id)
                .Select(x => x.d)
                .FirstOrDefault();

            if (match is null) continue;
            matched.Add(charge.Id);
            matched.Add(match.Id);
        }

        return txns.Select(t => matched.Contains(t.Id) ? t with { IsTransfer = true } : t).ToArray();
    }

    public static PeriodSummary Summarize(IEnumerable<LedgerTxn> txns, DateOnly start, DateOnly endInclusive)
    {
        long income = 0, spending = 0;
        foreach (var t in txns)
        {
            if (t.Date < start || t.Date > endInclusive) continue;
            income += t.IncomeCents;
            spending += t.SpendingCents;
        }
        return new PeriodSummary(start, endInclusive, income, spending);
    }

    /// <summary>Income and spending per calendar month, oldest first, ending with <paramref name="lastMonth"/>.</summary>
    public static IReadOnlyList<MonthCashFlow> MonthlyCashFlow(IEnumerable<LedgerTxn> txns, DateOnly lastMonth, int months)
    {
        var last = new DateOnly(lastMonth.Year, lastMonth.Month, 1);
        var first = last.AddMonths(-(months - 1));
        var buckets = Enumerable.Range(0, months).ToDictionary(i => first.AddMonths(i), _ => (income: 0L, spending: 0L));

        foreach (var t in txns)
        {
            var key = new DateOnly(t.Date.Year, t.Date.Month, 1);
            if (!buckets.TryGetValue(key, out var b)) continue;
            b.income += t.IncomeCents;
            b.spending += t.SpendingCents;
            buckets[key] = b;
        }

        return buckets.OrderBy(kv => kv.Key)
            .Select(kv => new MonthCashFlow(kv.Key, kv.Value.income, kv.Value.spending))
            .ToArray();
    }

    /// <summary>Biggest merchants by spending in the current period, with the previous period for comparison.</summary>
    public static IReadOnlyList<MerchantSpend> TopMerchants(
        IReadOnlyList<LedgerTxn> txns,
        DateOnly start, DateOnly end,
        DateOnly previousStart, DateOnly previousEnd,
        int take = 5)
    {
        var spending = txns.Where(t => t.SpendingCents != 0).ToArray();

        var previous = spending
            .Where(t => t.Date >= previousStart && t.Date <= previousEnd)
            .GroupBy(t => MerchantKey(t.Description))
            .ToDictionary(g => g.Key, g => g.Sum(t => t.SpendingCents));

        return spending
            .Where(t => t.Date >= start && t.Date <= end)
            .GroupBy(t => MerchantKey(t.Description))
            .Select(g => new MerchantSpend(
                g.Key,
                g.GroupBy(t => t.Description.Trim(), StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(x => x.Count()).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                    .First().Key,
                g.Sum(t => t.SpendingCents),
                previous.GetValueOrDefault(g.Key),
                g.Count()))
            .Where(m => m.SpendingCents > 0)
            .OrderByDescending(m => m.SpendingCents)
            .Take(take)
            .ToArray();
    }

    /// <summary>Spending per category (refunds net against their category); uncategorised spending is one row.</summary>
    public static IReadOnlyList<CategorySpend> SpendingByCategory(
        IReadOnlyList<LedgerTxn> txns,
        DateOnly start, DateOnly end,
        DateOnly previousStart, DateOnly previousEnd)
    {
        var spending = txns.Where(t => t.SpendingCents != 0).ToArray();

        var previous = spending
            .Where(t => t.Date >= previousStart && t.Date <= previousEnd)
            .GroupBy(t => t.Category?.Id)
            .ToDictionary(g => g.Key ?? 0, g => g.Sum(t => t.SpendingCents));

        return spending
            .Where(t => t.Date >= start && t.Date <= end)
            .GroupBy(t => t.Category?.Id)
            .Select(g => new CategorySpend(
                g.Key,
                g.First().Category?.Name ?? "Uncategorized",
                g.First().Category?.GroupName ?? "",
                g.Sum(t => t.SpendingCents),
                previous.GetValueOrDefault(g.Key ?? 0),
                g.Count()))
            .Where(c => c.SpendingCents > 0)
            .OrderByDescending(c => c.SpendingCents)
            .ToArray();
    }

    private static readonly HashSet<string> MerchantNoise = new(StringComparer.Ordinal)
    {
        "POS", "PURCHASE", "DEBIT", "CREDIT", "CARD", "CHECKCARD", "VISA", "ACH", "RECURRING", "PAYMENT", "PMT",
        "PYMT", "ONLINE", "WEB", "AUTO", "PAY", "BILL", "TO", "FROM", "REF", "ON", "THE", "INC", "LLC", "CO",
        "CORP", "TRANSFER", "XFER", "TRNSFR", "INST", "WWW", "COM",
    };

    /// <summary>Groups "AMAZON MKTPL*2K41" and "AMAZON MKTPL*9Z11" together: letters only, noise words dropped, first two words.</summary>
    public static string MerchantKey(string description)
    {
        var words = new string(description.ToUpperInvariant().Select(c => char.IsLetter(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 1 && !MerchantNoise.Contains(w))
            .Take(2)
            .ToArray();
        return words.Length > 0 ? string.Join(' ', words) : description.Trim().ToUpperInvariant();
    }
}
