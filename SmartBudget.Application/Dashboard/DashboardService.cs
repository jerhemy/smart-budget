using System.Globalization;
using SmartBudget.Application.Budgets;
using SmartBudget.Application.Recurring;
using SmartBudget.Application.Services;
using SmartBudget.Domain.Abstractions.Infrastructure;
using SmartBudget.Infrastructure;

namespace SmartBudget.Application.Dashboard;

/// <param name="StatementsThrough">Last imported transaction date (null if the account is empty).</param>
/// <param name="Change30Cents">Balance change over the 30 days ending at <paramref name="StatementsThrough"/>.</param>
public sealed record AccountOverview(
    long Id,
    string Name,
    long BalanceCents,
    long Change30Cents,
    DateOnly? StatementsThrough,
    IReadOnlyList<long> BalanceHistoryCents)
{
    /// <summary>A credit card or line of credit: the balance is what is owed.</summary>
    public bool IsCreditCard { get; init; }

    /// <summary>A card with no preset limit, so it has no utilization.</summary>
    public bool IsChargeCard { get; init; }

    /// <summary>The card's credit limit, when the user has set one.</summary>
    public long? CreditLimitCents { get; init; }

    /// <summary>What is left to spend on a card with a limit; negative when over it.</summary>
    public long? AvailableCreditCents => CreditLimitCents is { } limit ? limit + BalanceCents : null;
}

public sealed record UpcomingItem(DateOnly Date, string Name, long AccountId, string AccountName, long AmountCents, RecurringCadence Cadence);

/// <summary>Recurring deposits (pay, benefits…) forecast for the rest of the reference month, not yet in any statement.</summary>
/// <param name="Through">Last day of the month the deposits are expected in.</param>
public sealed record ExpectedIncome(DateOnly Through, IReadOnlyList<UpcomingItem> Deposits)
{
    public static ExpectedIncome None(DateOnly through) => new(through, []);

    public long TotalCents => Deposits.Sum(d => d.AmountCents);
}

/// <param name="DailyCents">Projected balance of the bank accounts together; index 0 is today.</param>
public sealed record ForecastSummary(IReadOnlyList<long> DailyCents, int RecurringCount, DateOnly? OldestStatementDate);

public sealed record DashboardSnapshot(
    DateOnly Today,
    DateOnly ReferenceDate,
    long TotalBalanceCents,
    IReadOnlyList<long> BalanceHistoryCents,
    ForecastSummary Forecast,
    IReadOnlyList<AccountOverview> Accounts,
    PeriodSummary ThisPeriod,
    PeriodSummary PreviousPeriod,
    long AverageSpendingCents,
    IReadOnlyList<MonthCashFlow> CashFlow,
    IReadOnlyList<MerchantSpend> TopMerchants,
    IReadOnlyList<CategorySpend> SpendingByCategory,
    int UncategorizedCount,
    BudgetMonth Budget,
    IReadOnlyList<UpcomingItem> Upcoming,
    IReadOnlyList<LedgerTxn> Recent,
    IReadOnlyList<Insight> Insights,
    int TransfersExcluded,
    ExpectedIncome ExpectedIncome,
    IReadOnlyList<AccountBalanceTrend> BalanceTrends)
{
    /// <summary>Net for the reference month if the expected deposits arrive and nothing more is spent.</summary>
    public long NetWithExpectedIncomeCents => ThisPeriod.NetCents + ExpectedIncome.TotalCents;

    /// <summary>The month the "this month" figures describe (latest month with statement data).</summary>
    public DateOnly ReferenceMonth => new(ReferenceDate.Year, ReferenceDate.Month, 1);
}

/// <summary>Builds everything the dashboard shows in one pass over the accounts.</summary>
public sealed class DashboardService(
    IAccountRepository accounts,
    ITransactionRepository transactions,
    RecurringService recurring,
    CategoryService categories,
    IBudgetRepository budgets)
{
    public const int ForecastDays = 90;
    public const int UpcomingDays = 30;
    public const int CashFlowMonths = 12;
    public const int StaleAfterDays = 35;

    public async Task<DashboardSnapshot> GetAsync(DateOnly today, CancellationToken ct)
    {
        var tomorrow = today.AddDays(1);
        var all = await accounts.GetAllAsync(ct);

        // ---- Combined balance + history: balance at the start of each of the last 12 months, then today ----
        // (The WinForms dashboard filled this array newest-first and then overwrote the last point with
        // today's balance, so the sparkline ran backwards and its "this month" delta used the wrong month.)
        var currentMonth = new DateOnly(today.Year, today.Month, 1);

        // The headline balance is money held: bank accounts only. What is owed on cards is a debt, shown on its own.
        var banks = all.Where(a => !a.IsCreditCard).ToArray();
        async Task<long> CashBefore(DateOnly date)
        {
            var sum = banks.Sum(a => a.OpeningBalanceCents);
            foreach (var a in banks) sum += await transactions.GetSumBeforeDateAsync(a.Id, date, ct);
            return sum;
        }

        var cashBalance = await CashBefore(tomorrow);
        var history = new long[13];
        for (var i = 0; i < 12; i++)
            history[i] = await CashBefore(currentMonth.AddMonths(i - 11));
        history[12] = cashBalance;

        // ---- Per account: statements horizon, recurring snapshot, balances ----
        var horizons = new Dictionary<long, DateOnly?>();
        var snapshots = new List<(string AccountName, RecurringSnapshot Snapshot)>();
        foreach (var a in all)
        {
            horizons[a.Id] = await transactions.GetLastPostedDateAsync(a.Id, ct);
            snapshots.Add((a.Name, await recurring.GetSnapshotAsync(a.Id, ct)));
        }

        // "This month" means the latest month we have statements for, so stale imports still show something useful.
        var referenceDate = horizons.Values.Where(h => h.HasValue).Select(h => h!.Value).DefaultIfEmpty(today).Max();
        if (referenceDate > today) referenceDate = today;
        var refMonth = new DateOnly(referenceDate.Year, referenceDate.Month, 1);

        var ledger = new List<LedgerTxn>();
        var overviews = new List<AccountOverview>();
        var trends = new List<AccountBalanceTrend>();
        foreach (var (a, index) in all.Select((a, i) => (a, i)))
        {
            var rows = await transactions.GetForRangeAsync(a.Id, refMonth.AddMonths(-CashFlowMonths), tomorrow, ct);
            ledger.AddRange(rows.Select(r => new LedgerTxn(r.Id, a.Id, a.Name, r.Date, r.Description ?? "", r.AmountCents, r.Source)
            {
                ExplicitCategoryId = r.CategoryId,
            }));

            async Task<long> BalanceBefore(DateOnly d) => a.OpeningBalanceCents + await transactions.GetSumBeforeDateAsync(a.Id, d, ct);

            var balance = await BalanceBefore(tomorrow);
            var asOf = horizons[a.Id] ?? today;
            var change30 = await BalanceBefore(asOf.AddDays(1)) - await BalanceBefore(asOf.AddDays(-29));

            // Six months of month-start balances ending at the statement date, so stale imports still show a trend.
            var asOfMonth = new DateOnly(asOf.Year, asOf.Month, 1);
            var points = new long[7];
            for (var i = 0; i < 6; i++)
                points[i] = await BalanceBefore(asOfMonth.AddMonths(i - 5));
            points[6] = await BalanceBefore(asOf.AddDays(1));

            overviews.Add(new AccountOverview(a.Id, a.Name, balance, change30, horizons[a.Id], points)
            {
                IsCreditCard = a.IsCreditCard,
                IsChargeCard = a.IsChargeCard,
                CreditLimitCents = a.EffectiveCreditLimitCents,
            });

            // Daily balance a year back and a year ahead. Recurring items are only projected for
            // MaxForecastMonths past the last statement, so the line stops there instead of going flat.
            var recurringSnapshot = snapshots[index].Snapshot;
            var trendStart = today.AddMonths(-BalanceTrend.Months);
            var trendEnd = horizons[a.Id] is { } h
                ? Max(today, Min(today.AddMonths(BalanceTrend.Months), h.AddMonths(RecurringService.MaxForecastMonths)))
                : today;
            var changes = (await transactions.GetForRangeAsync(a.Id, trendStart, trendEnd.AddDays(1), ct))
                .Concat(RecurringService.Project(recurringSnapshot, trendStart, trendEnd.AddDays(1)))
                .Select(r => (r.Date, r.AmountCents));
            trends.Add(new AccountBalanceTrend(
                a.Id, a.Name, today,
                BalanceTrend.Build(await BalanceBefore(trendStart), trendStart, trendEnd, Min(horizons[a.Id] ?? today, today), changes),
                recurringSnapshot.Series.Count(x => x.IsForecast))
            {
                IsCreditCard = a.IsCreditCard,
                CreditLimitCents = a.EffectiveCreditLimitCents,
            });
        }

        var resolver = await categories.GetResolverAsync(snapshots.Select(s => s.Snapshot), ct);
        var marked = LedgerAnalytics.MarkTransfers(CategoryService.ApplyCategories(ledger, resolver));

        // ---- This month vs the same days of last month, and vs the 3 months before ----
        static DateOnly MonthEnd(DateOnly m) => m.AddMonths(1).AddDays(-1);
        DateOnly SameDays(DateOnly monthStart) => Min(monthStart.AddDays(referenceDate.Day - 1), MonthEnd(monthStart));

        var thisPeriod = LedgerAnalytics.Summarize(marked, refMonth, referenceDate);
        var prevMonth = refMonth.AddMonths(-1);
        var prevPeriod = LedgerAnalytics.Summarize(marked, prevMonth, SameDays(prevMonth));
        var averageSpending = (long)Enumerable.Range(1, 3)
            .Select(k => refMonth.AddMonths(-k))
            .Select(m => LedgerAnalytics.Summarize(marked, m, SameDays(m)).SpendingCents)
            .Average();

        // ---- Forecast, upcoming ----
        // The projection follows the headline balance: bank accounts only, so card debt is never netted into it.
        var held = all.Select((a, i) => (Account: a, Index: i)).Where(x => !x.Account.IsCreditCard).ToArray();
        var forecast = await BuildForecastAsync(
            held.Select(x => x.Account.Id).ToArray(),
            held.Select(x => snapshots[x.Index]).ToList(),
            today, cashBalance, ct);

        var upcoming = all.Zip(snapshots)
            // Each occurrence carries its own series: two series can share a name (two payments to one payee).
            .SelectMany(x => RecurringService.ProjectOccurrences(x.Second.Snapshot, tomorrow, today.AddDays(UpcomingDays + 1))
                .Select(p => new UpcomingItem(p.Date, p.Series.Name, x.First.Id, x.First.Name, p.AmountCents, p.Series.Cadence)))
            .OrderBy(u => u.Date).ThenBy(u => u.AmountCents)
            .ToArray();

        var recent = marked.Where(t => t.Date <= today)
            .OrderByDescending(t => t.Date).ThenByDescending(t => t.Id)
            .Take(8)
            .ToArray();

        var budget = BudgetCalculator.Build(marked, resolver.Categories, await budgets.GetAllAsync(ct), refMonth, referenceDate);

        var uncategorized = marked.Count(t => t.Date >= refMonth && t.Date <= referenceDate
                                              && t.Category is null && (t.IsIncome || t.IsSpending));

        var expectedIncome = BuildExpectedIncome(marked, snapshots, refMonth);

        // With cards present the overdraft warning says it is about the bank accounts.
        var cashForecast = all.Any(a => a.IsCreditCard) ? forecast : null;

        var insights = BuildInsights(today, referenceDate, overviews, forecast, thisPeriod, prevPeriod,
            averageSpending, marked, snapshots, uncategorized, budget, expectedIncome, cashForecast);

        return new DashboardSnapshot(
            today, referenceDate, cashBalance, history, forecast, overviews,
            thisPeriod, prevPeriod, averageSpending,
            LedgerAnalytics.MonthlyCashFlow(marked, refMonth, CashFlowMonths),
            LedgerAnalytics.TopMerchants(marked, refMonth, referenceDate, prevMonth, SameDays(prevMonth)),
            LedgerAnalytics.SpendingByCategory(marked, refMonth, referenceDate, prevMonth, SameDays(prevMonth)),
            uncategorized,
            budget,
            upcoming, recent, insights,
            marked.Count(t => t.IsTransfer),
            expectedIncome,
            trends);
    }

    /// <summary>
    /// Recurring deposits forecast between each account's last statement and the end of <paramref name="month"/>.
    /// Projection starts after an account's statements end, so nothing already imported is counted twice.
    /// A recurring deposit that the ledger treats as a transfer (or otherwise not as income) is left out,
    /// so this adds up with the income figure it is shown beside.
    /// </summary>
    public static ExpectedIncome BuildExpectedIncome(
        IReadOnlyList<LedgerTxn> ledger,
        IReadOnlyList<(string AccountName, RecurringSnapshot Snapshot)> recurringByAccount,
        DateOnly month)
    {
        month = new DateOnly(month.Year, month.Month, 1);
        var nextMonth = month.AddMonths(1);
        var countsAsIncome = ledger.ToDictionary(t => t.Id, t => t.IsIncome);

        bool IsIncomeSeries(RecurringSeries series)
        {
            var known = series.TransactionIds.Where(countsAsIncome.ContainsKey).ToArray();
            return known.Length == 0 || known.Count(id => countsAsIncome[id]) * 2 > known.Length;
        }

        var deposits = recurringByAccount
            .SelectMany(r => RecurringService.ProjectOccurrences(r.Snapshot, month, nextMonth)
                .Where(o => o.Series.Kind == RecurringKind.Income && o.AmountCents > 0 && IsIncomeSeries(o.Series))
                .Select(o => new UpcomingItem(o.Date, o.Series.Name, r.Snapshot.AccountId, r.AccountName, o.AmountCents, o.Series.Cadence)))
            .OrderBy(d => d.Date).ThenByDescending(d => d.AmountCents)
            .ToArray();

        return new ExpectedIncome(nextMonth.AddDays(-1), deposits);
    }

    private async Task<ForecastSummary> BuildForecastAsync(
        long[] accountIds,
        List<(string AccountName, RecurringSnapshot Snapshot)> snapshots,
        DateOnly today, long balanceToday, CancellationToken ct)
    {
        var end = today.AddDays(ForecastDays + 1);
        var changes = new Dictionary<DateOnly, long>();
        long catchUp = 0; // projected items between the last statement and today
        foreach (var (_, snapshot) in snapshots)
        {
            foreach (var p in RecurringService.Project(snapshot, DateOnly.MinValue, end))
            {
                if (p.Date <= today) catchUp += p.AmountCents;
                else changes[p.Date] = changes.GetValueOrDefault(p.Date) + p.AmountCents;
            }
        }

        // Real transactions already entered for future dates (e.g. manual entries).
        foreach (var id in accountIds)
            foreach (var t in await transactions.GetForRangeAsync(id, today.AddDays(1), end, ct))
                changes[t.Date] = changes.GetValueOrDefault(t.Date) + t.AmountCents;

        var daily = new long[ForecastDays + 1];
        daily[0] = balanceToday + catchUp;
        for (var d = 1; d <= ForecastDays; d++)
            daily[d] = daily[d - 1] + changes.GetValueOrDefault(today.AddDays(d));

        var horizons = snapshots.Select(s => s.Snapshot.DataHorizon).Where(h => h.HasValue).Select(h => h!.Value).ToArray();
        return new ForecastSummary(
            daily,
            snapshots.Sum(s => s.Snapshot.Series.Count(x => x.IsForecast)),
            horizons.Length > 0 ? horizons.Min() : null);
    }

    /// <summary>Rules for the "Needs attention" list. Ordered by severity, at most eight.</summary>
    public static IReadOnlyList<Insight> BuildInsights(
        DateOnly today,
        DateOnly referenceDate,
        IReadOnlyList<AccountOverview> accounts,
        ForecastSummary forecast,
        PeriodSummary thisPeriod,
        PeriodSummary prevPeriod,
        long averageSpendingCents,
        IReadOnlyList<LedgerTxn> ledger,
        IReadOnlyList<(string AccountName, RecurringSnapshot Snapshot)> recurringByAccount,
        int uncategorizedCount = 0,
        BudgetMonth? budget = null,
        ExpectedIncome? expectedIncome = null,
        ForecastSummary? cashForecast = null)
    {
        var c = CultureInfo.CurrentCulture;
        string Money(long cents) => (cents / 100m).ToString("C", c);
        var monthName = referenceDate.ToString("MMMM", c);
        var list = new List<Insight>();

        // 1. Projected overdraft: bank accounts only when there are credit cards, whose balances are debt by design.
        var daily = (cashForecast ?? forecast).DailyCents;
        var firstNegative = Enumerable.Range(0, daily.Count).FirstOrDefault(i => daily[i] < 0, -1);
        if (firstNegative >= 0)
        {
            var low = daily.Min();
            list.Add(new Insight(
                firstNegative <= UpcomingDays ? InsightSeverity.Critical : InsightSeverity.Warning,
                firstNegative == 0 ? "Projected balance is already negative" : $"Balance projected to go negative in {firstNegative} days",
                $"{(cashForecast is null ? "Combined balance" : "The balance of your bank accounts")} drops below zero around {today.AddDays(firstNegative):MMM d} and bottoms out at {Money(low)}. " +
                "Forecasts only include recurring items.",
                InsightAction.Recurring));
        }

        // 2. Stale statements (one item, however many accounts are behind)
        var stale = accounts.Where(a => a.StatementsThrough is { } s && s < today.AddDays(-StaleAfterDays)).ToArray();
        if (stale.Length == 1)
        {
            list.Add(new Insight(
                InsightSeverity.Warning,
                $"{stale[0].Name}: statements end {stale[0].StatementsThrough:MMM d, yyyy}",
                "Import a newer statement to keep balances and forecasts accurate.",
                InsightAction.Import));
        }
        else if (stale.Length > 1)
        {
            var oldest = stale.Min(a => a.StatementsThrough!.Value);
            var newest = stale.Max(a => a.StatementsThrough!.Value);
            list.Add(new Insight(
                InsightSeverity.Warning,
                $"{stale.Length} accounts need newer statements",
                (oldest == newest ? $"Statements end {oldest:MMM d, yyyy} for " : $"Statements end between {oldest:MMM d, yyyy} and {newest:MMM d, yyyy} for ") +
                string.Join(", ", stale.Select(a => a.Name)) + ". Import newer ones to keep balances and forecasts accurate.",
                InsightAction.Import));
        }

        // 3. Spending vs the 3-month average for the same days
        if (averageSpendingCents > 0 && thisPeriod.SpendingCents > 0)
        {
            var change = (double)(thisPeriod.SpendingCents - averageSpendingCents) / averageSpendingCents;
            if (Math.Abs(change) >= 0.15)
            {
                list.Add(new Insight(
                    change > 0 ? InsightSeverity.Warning : InsightSeverity.Good,
                    $"Spending is {(change > 0 ? "up" : "down")} {Math.Abs(change):P0} in {monthName}",
                    $"{Money(thisPeriod.SpendingCents)} through {referenceDate:MMM d} vs a {Money(averageSpendingCents)} average for the same days of the previous 3 months."));
            }
        }

        // 4. Earned vs spent
        //    Deposits still expected this month are added to the picture: being behind before payday isn't a problem.
        if (thisPeriod.IncomeCents > 0 || thisPeriod.SpendingCents > 0)
        {
            var soFar = $"Spending {Money(thisPeriod.SpendingCents)} vs income {Money(thisPeriod.IncomeCents)} ({Money(thisPeriod.NetCents)})";
            var expectedCents = expectedIncome?.TotalCents ?? 0;

            if (expectedCents <= 0)
            {
                list.Add(thisPeriod.NetCents < 0
                    ? new Insight(InsightSeverity.Warning, $"You spent more than you earned in {monthName}", soFar + ".")
                    : new Insight(InsightSeverity.Good, $"You kept {thisPeriod.SavingsRate:P0} of your income in {monthName}",
                        $"Income {Money(thisPeriod.IncomeCents)}, spending {Money(thisPeriod.SpendingCents)}, net {Money(thisPeriod.NetCents)}."));
            }
            else
            {
                // Kept to one short line in whole dollars: the month card has the full figures and the deposit list.
                string Whole(long cents) => (cents / 100m).ToString("C0", c);
                var netWithExpected = thisPeriod.NetCents + expectedCents;
                var detail = $"Net {Whole(thisPeriod.NetCents)} so far; +{Whole(expectedCents)} expected by {expectedIncome!.Through:MMM d} " +
                             (thisPeriod.NetCents < 0 && netWithExpected < 0 ? "still leaves" : "brings") +
                             $" the month {(netWithExpected < 0 ? "at" : "to")} {Whole(netWithExpected)}.";

                list.Add(thisPeriod.NetCents >= 0
                    ? new Insight(InsightSeverity.Good, $"You kept {thisPeriod.SavingsRate:P0} of your income in {monthName}", detail)
                    : netWithExpected >= 0
                        ? new Insight(InsightSeverity.Info, $"Spending is ahead of income so far in {monthName}", detail)
                        : new Insight(InsightSeverity.Warning, $"You're on track to spend more than you earn in {monthName}", detail));
            }
        }

        // 5. Unusually large one-off charges this month (not recurring, not transfers)
        var recurringIds = recurringByAccount
            .SelectMany(r => r.Snapshot.Series)
            .SelectMany(s => s.Series.TransactionIds)
            .ToHashSet();
        var monthStart = new DateOnly(referenceDate.Year, referenceDate.Month, 1);
        var typical = ledger
            .Where(t => t.IsSpending && t.Date >= monthStart.AddMonths(-6) && !recurringIds.Contains(t.Id))
            .Select(t => -t.AmountCents)
            .OrderBy(x => x)
            .ToArray();
        if (typical.Length >= 10)
        {
            var median = typical[typical.Length / 2];
            var threshold = Math.Max(median * 5, 20000); // 5x a typical purchase and at least $200
            foreach (var t in ledger
                         .Where(t => t.IsSpending && t.Date >= monthStart && t.Date <= referenceDate
                                     && !recurringIds.Contains(t.Id) && !IsBillPayment(t.Description)
                                     && -t.AmountCents >= threshold)
                         .OrderBy(t => t.AmountCents)
                         .Take(2))
            {
                list.Add(new Insight(
                    InsightSeverity.Info,
                    $"Large charge: {t.Description}",
                    $"{Money(-t.AmountCents)} on {t.Date:MMM d} in {t.AccountName}, about {(double)-t.AmountCents / median:0}x your typical purchase.",
                    InsightAction.Account, t.AccountId, t.Date));
            }
        }

        // 6. Recurring changes: newly started and recently stopped
        foreach (var (accountName, snapshot) in recurringByAccount)
        {
            if (snapshot.DataHorizon is not { } horizon) continue;
            foreach (var s in snapshot.Series)
            {
                var kind = s.Series.Kind == RecurringKind.Bill ? "bill" : "income";
                if (s.IsActive && s.Series.FirstSeen >= horizon.AddDays(-75))
                {
                    list.Add(new Insight(InsightSeverity.Info, $"New recurring {kind}: {s.Series.Name}",
                        $"{Money(Math.Abs(s.Series.AmountCents))} {s.Series.Cadence.ToString().ToLowerInvariant()} in {accountName}, first seen {s.Series.FirstSeen:MMM d}.",
                        InsightAction.Recurring, snapshot.AccountId));
                }
                else if (!s.IsActive && s.Series.LastSeen >= horizon.AddDays(-120))
                {
                    list.Add(new Insight(InsightSeverity.Info, $"Recurring {kind} stopped: {s.Series.Name}",
                        $"Last seen {s.Series.LastSeen:MMM d} in {accountName}. It is no longer in your forecast.",
                        InsightAction.Recurring, snapshot.AccountId));
                }
            }
        }

        // 7. Budgets: over budget, then on pace to go over
        if (budget is not null)
        {
            foreach (var b in budget.Budgeted.Where(b => b.Status == BudgetStatus.OverBudget)
                         .OrderBy(b => b.RemainingCents).Take(3))
            {
                list.Add(new Insight(InsightSeverity.Warning, $"Over budget: {b.Category.Name}",
                    $"{Money(b.SpentCents)} spent of {Money(b.BudgetCents ?? 0)} in {monthName}, over by {Money(-b.RemainingCents)}.",
                    InsightAction.Budgets));
            }
            foreach (var b in budget.Budgeted.Where(b => b.Status == BudgetStatus.OnPaceToExceed)
                         .OrderByDescending(b => b.ProjectedCents - b.BudgetCents).Take(2))
            {
                list.Add(new Insight(InsightSeverity.Info, $"{b.Category.Name} is on pace to go over",
                    $"At this pace you'll spend about {Money(b.ProjectedCents ?? 0)} this month against a {Money(b.BudgetCents ?? 0)} budget.",
                    InsightAction.Budgets));
            }
        }

        // 8. Uncategorised transactions this month
        if (uncategorizedCount > 0)
        {
            list.Add(new Insight(
                InsightSeverity.Info,
                $"{uncategorizedCount} transaction{(uncategorizedCount == 1 ? "" : "s")} in {monthName} need a category",
                "Categorize a merchant once and every past and future transaction from it follows.",
                InsightAction.Categories));
        }

        return list.OrderBy(i => i.Severity).Take(8).ToArray();
    }

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private static readonly HashSet<string> PaymentWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "PAYMENT", "PAYMENTS", "PMT", "PYMT", "EPAYMENT", "AUTOPAY", "AUTOPYMT",
    };

    /// <summary>
    /// Credit-card and loan payments ("EXAMPLE EPAYMENT ACH PMT", "EXAMPLE CREDIT CRD AUTOPAY") move money to
    /// another account rather than buying something, so they aren't flagged as unusual purchases.
    /// </summary>
    public static bool IsBillPayment(string description) =>
        description.Split([' ', '*', '-', '/'], StringSplitOptions.RemoveEmptyEntries).Any(PaymentWords.Contains);
}
